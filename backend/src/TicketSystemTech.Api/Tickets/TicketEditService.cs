using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TicketSystemTech.Api.Contracts;
using TicketSystemTech.Api.Services;
using TicketSystemTech.Application.Common;
using TicketSystemTech.Application.Common.Interfaces;
using TicketSystemTech.Domain.Entities;
using TicketSystemTech.Domain.Enums;
using TicketSystemTech.Infrastructure.Persistence;
using TicketSystemTech.Infrastructure.Services;
using static TicketSystemTech.Api.Tickets.TicketHelpers;

namespace TicketSystemTech.Api.Tickets;

/// <summary>Correcting a ticket and removing one. Staff correct (and the correction is written in the ticket's feed); only an administrator removes.</summary>
public interface ITicketEditService
{
    /// <summary>Changes what was written on the ticket (title, description) and what staff set on it (priority, due date, help topic, category). What changed is recorded in its feed.</summary>
    Task<Outcome<TicketDetailDto>> UpdateAsync(Guid id, UpdateTicketRequest request);

    /// <summary>Removes the ticket for good, with its replies, files, work time and everything the knowledge base kept of it. Administrator only. The deed is kept in the audit trail.</summary>
    Task<Outcome<Done>> DeleteAsync(Guid id);
}

public sealed class TicketEditService : ITicketEditService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IHtmlSanitizerService _html;
    private readonly IKnowledgeBaseIndexQueue _indexQueue;
    private readonly IFileStorage _files;
    private readonly ITicketQueries _queries;
    private readonly ILogger<TicketEditService> _log;

    public TicketEditService(AppDbContext db, ICurrentUserService currentUser, IHtmlSanitizerService html, IKnowledgeBaseIndexQueue indexQueue,
        IFileStorage files, ITicketQueries queries, ILogger<TicketEditService> log)
    {
        _db = db;
        _currentUser = currentUser;
        _html = html;
        _indexQueue = indexQueue;
        _files = files;
        _queries = queries;
        _log = log;
    }

    /// <summary>The longest piece of the old text that is kept in the audit trail when a description is replaced.</summary>
    private const int KeptOfOldText = 4000;

    public async Task<Outcome<TicketDetailDto>> UpdateAsync(Guid id, UpdateTicketRequest request)
    {
        var ticket = await _db.Tickets.FirstOrDefaultAsync(t => t.Id == id);
        if (ticket is null) return Outcome<TicketDetailDto>.NotFound();
        if (!TicketAccess.CanAccess(ticket, _currentUser)) return Outcome<TicketDetailDto>.Forbidden();

        var title = (request.Title ?? string.Empty).Trim();
        if (title.Length == 0) return Outcome<TicketDetailDto>.Invalid("Please give the ticket a title.");
        if (HtmlText.IsBlank(request.Description)) return Outcome<TicketDetailDto>.Invalid("Please describe the problem.");
        var description = _html.Sanitize(request.Description);

        var changes = new List<string>();
        string? oldDescription = null;

        if (!string.Equals(ticket.Title, title, StringComparison.Ordinal))
        {
            changes.Add($"title changed from <b>{H(ticket.Title)}</b> to <b>{H(title)}</b>");
            ticket.Title = title;
        }

        if (!string.Equals(ticket.Description, description, StringComparison.Ordinal))
        {
            oldDescription = ticket.Description;
            changes.Add("description changed");
            ticket.Description = description;
        }

        // What staff set when they open a ticket exists only once it is opened: a new ticket has no priority or due date yet to correct.
        if (ticket.Status != TicketStatus.New)
        {
            if (request.Priority is { } priority && priority != ticket.Priority)
            {
                changes.Add($"priority changed from <b>{H(ticket.Priority?.ToString() ?? "-")}</b> to <b>{H(priority.ToString())}</b>");
                ticket.Priority = priority;
            }

            if (request.DueDateUtc is { } due)
            {
                var dueUtc = AsUtc(due);
                if (dueUtc != ticket.DueDateUtc)
                {
                    changes.Add($"due date changed from <b>{H(Day(ticket.DueDateUtc))}</b> to <b>{H(Day(dueUtc))}</b>");
                    ticket.DueDateUtc = dueUtc;
                    ticket.OverdueNotifiedAtUtc = null; // a new date: the alert for being late can fire for it
                }
            }
        }

        if (request.HelpTopicId is { } topicId && topicId != ticket.HelpTopicId)
        {
            var topic = await _db.HelpTopics.AsNoTracking().FirstOrDefaultAsync(h => h.Id == topicId && h.IsActive);
            if (topic is null) return Outcome<TicketDetailDto>.Invalid("Help topic not found.");
            var was = ticket.HelpTopicId is { } wasId ? await _db.HelpTopics.AsNoTracking().Where(h => h.Id == wasId).Select(h => h.Name).FirstOrDefaultAsync() : null;
            changes.Add($"help topic changed from <b>{H(was ?? "-")}</b> to <b>{H(topic.Name)}</b>");
            ticket.HelpTopicId = topicId;
        }

        if (request.CategoryId is { } categoryId && categoryId != ticket.CategoryId)
        {
            var category = await _db.TicketCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoryId && c.IsActive);
            if (category is null) return Outcome<TicketDetailDto>.Invalid("Category not found.");
            var was = ticket.CategoryId is { } wasId ? await _db.TicketCategories.AsNoTracking().Where(c => c.Id == wasId).Select(c => c.Name).FirstOrDefaultAsync() : null;
            changes.Add($"category changed from <b>{H(was ?? "-")}</b> to <b>{H(category.Name)}</b>");
            ticket.CategoryId = categoryId;
        }

        if (changes.Count == 0) return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(id));

        var editor = await _db.Users.FirstAsync(u => u.Id == _currentUser.UserId);
        _db.TicketMessages.Add(new TicketMessage
        {
            TicketId = ticket.Id,
            AuthorId = editor.Id,
            Type = MessageType.SystemEvent,
            BodyHtml = $"<p>Ticket edited by {FullName(editor)}: {string.Join("; ", changes)}.</p>"
        });

        var kept = oldDescription is null ? null : (oldDescription.Length > KeptOfOldText ? oldDescription[..KeptOfOldText] : oldDescription);
        _db.Audit(_currentUser.UserId, "TicketEdited", nameof(Ticket), ticket.Id,
            $"Ticket #{ticket.TicketNumber}: {string.Join("; ", changes.Select(c => System.Text.RegularExpressions.Regex.Replace(c, "<[^>]+>", "")))}" +
            (kept is null ? "" : $" | before: {kept}"));
        await _db.SaveChangesAsync();

        // A closed ticket is in the knowledge base with its text as it was: it is indexed again with the corrected one.
        if (ticket.Status == TicketStatus.Closed) _indexQueue.Enqueue(ticket.Id);

        return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(id));
    }

    public async Task<Outcome<Done>> DeleteAsync(Guid id)
    {
        if (_currentUser.Role != UserRole.Admin) return Outcome<Done>.Forbidden();

        var ticket = await _db.Tickets.Include(t => t.Attachments).FirstOrDefaultAsync(t => t.Id == id);
        if (ticket is null) return Outcome<Done>.NotFound();

        var files = ticket.Attachments.Select(a => a.FileUrl).Where(f => !string.IsNullOrEmpty(f)).Distinct().ToList();
        var messages = await _db.TicketMessages.CountAsync(m => m.TicketId == id);
        var sessions = await _db.TicketWorkSessions.CountAsync(s => s.TicketId == id);

        // What has no foreign key to the ticket and would be left pointing at nothing: the lines in people's lists that open it, and the mark on an
        // e-mail that says it became this ticket (the e-mail can then be made into a ticket again).
        _db.Notifications.RemoveRange(await _db.Notifications.Where(n => n.TicketId == id).ToListAsync());
        foreach (var mark in await _db.EmailTicketMarks.Where(m => m.ConvertedTicketId == id).ToListAsync()) mark.ConvertedTicketId = null;

        _db.Tickets.Remove(ticket); // its replies, files, assignees, work time and the knowledge base's pieces of it go with it (cascade)
        _db.Audit(_currentUser.UserId, "TicketDeleted", nameof(Ticket), ticket.Id,
            $"Ticket #{ticket.TicketNumber} \"{ticket.Title}\" ({ticket.Status}), client {ticket.ClientId}, company {ticket.CompanyId}, branch {ticket.DepartmentId?.ToString() ?? "-"}, " +
            $"created {ticket.CreatedAt:yyyy-MM-dd HH:mm}; {messages} entries, {sessions} work sessions, {files.Count} files");
        await _db.SaveChangesAsync();

        // The files go after the row is gone: if removing the row had failed, the ticket would still have been whole.
        foreach (var file in files)
        {
            try
            {
                await _files.DeleteAsync(file);
            }
            catch (Exception e)
            {
                _log.LogWarning(e, "A file of the deleted ticket {Number} could not be removed: {File}", ticket.TicketNumber, file);
            }
        }

        return Outcome<Done>.Ok(Done.Value);
    }

    private static string Day(DateTime? utc) => utc is { } value ? value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "-";
}

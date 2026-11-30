using Microsoft.EntityFrameworkCore;
using TicketSystemTech.Api.Contracts;
using TicketSystemTech.Api.Notifications;
using TicketSystemTech.Api.Emails;
using TicketSystemTech.Api.Services;
using TicketSystemTech.Application.Common;
using TicketSystemTech.Application.Common.Interfaces;
using TicketSystemTech.Domain.Entities;
using TicketSystemTech.Domain.Enums;
using TicketSystemTech.Domain.Workflow;
using TicketSystemTech.Infrastructure.Persistence;
using TicketSystemTech.Infrastructure.Services;
using static TicketSystemTech.Api.Tickets.TicketHelpers;

namespace TicketSystemTech.Api.Tickets;

/// <summary>New tickets: from a client, or from staff on behalf of a client who phoned.</summary>
public interface ITicketCreationService
{
    /// <param name="rawKey">The Idempotency-Key header as it came, or null when there was none.</param>
    Task<Outcome<TicketDetailDto>> CreateAsync(CreateTicketRequest request, string? rawKey);

    /// <summary>
    /// Staff creates a ticket on behalf of a client who reported the issue verbally (e.g. by phone) rather
    /// than through the client portal. The ticket is created and opened in one step, and appears exactly as
    /// if the client had submitted it themselves.
    /// </summary>
    Task<Outcome<TicketDetailDto>> CreateOnBehalfAsync(CreateTicketOnBehalfRequest request, string? rawKey);
}

public sealed class TicketCreationService : ITicketCreationService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly ITicketNumberGenerator _ticketNumberGenerator;
    private readonly INotifier _notifier;
    private readonly IHtmlSanitizerService _html;
    private readonly ITicketQueries _queries;
    private readonly ITicketRouting _routing;
    private readonly ITicketIdempotency _idempotency;
    private readonly IEmailIntegrationService _mailbox;
    private readonly IFileStorage _fileStorage;
    private readonly TimeProvider _time;
    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    public TicketCreationService(
        AppDbContext db, ICurrentUserService currentUser, ITicketNumberGenerator ticketNumberGenerator, INotifier notifier, IHtmlSanitizerService html, ITicketQueries queries,
        ITicketRouting routing, ITicketIdempotency idempotency, IEmailIntegrationService mailbox, IFileStorage fileStorage, TimeProvider time)
    {
        _mailbox = mailbox;
        _fileStorage = fileStorage;
        _db = db;
        _currentUser = currentUser;
        _ticketNumberGenerator = ticketNumberGenerator;
        _notifier = notifier;
        _html = html;
        _queries = queries;
        _routing = routing;
        _idempotency = idempotency;
        _time = time;
    }

    public async Task<Outcome<TicketDetailDto>> CreateAsync(CreateTicketRequest request, string? rawKey)
    {
        var clientId = _currentUser.UserId!.Value;

        var (idempotencyKey, keyError) = TicketIdempotency.Check(rawKey);
        if (keyError is not null) return Outcome<TicketDetailDto>.Invalid(keyError);
        if (idempotencyKey is not null && await _idempotency.FindPreviousAsync(clientId, idempotencyKey) is { } previous)
            return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(previous)); // a retry of a request that already succeeded

        var companyId = _currentUser.CompanyId;
        if (companyId is null)
            return Outcome<TicketDetailDto>.Invalid("Your account is not linked to a company.");

        if (HtmlText.IsBlank(request.Description)) return Outcome<TicketDetailDto>.Invalid("Please describe the problem.");

        var department = await _db.Departments.FirstOrDefaultAsync(d => d.Id == request.DepartmentId && d.IsActive);
        if (department is null) return Outcome<TicketDetailDto>.Invalid("Please select a valid branch.");

        var client = await _db.Users.FirstAsync(u => u.Id == clientId);
        var company = await _db.Companies.FirstAsync(c => c.Id == companyId.Value);

        var ticket = new Ticket
        {
            TicketNumber = await _ticketNumberGenerator.NextAsync(),
            Title = request.Title,
            Description = _html.Sanitize(request.Description),
            ClientId = clientId,
            CompanyId = companyId.Value,
            DepartmentId = department.Id,
            Status = TicketStatus.New
        };
        _db.Tickets.Add(ticket);

        // Ticket is routed to the branch the client picked — only that branch's staff are notified/emailed for triage.
        var staff = await _db.Users.Where(u => u.Role == UserRole.Employee && u.IsActive).WorkingIn(_db, department.Id).ToListAsync();
        var submitted = new NewTicketEvent(ticket, staff, client, company.Name);
        _db.Notifications.AddRange(_notifier.InApp(submitted));
        _db.EmailOutbox.AddRange(_notifier.Emails(submitted));

        // The ticket, its in-app notifications and the idempotency record commit together or not at all, so a
        // retry can never find a ticket without its notifications (or notifications without a ticket).
        var raced = await _idempotency.SaveAsync(clientId, idempotencyKey, ticket.Id);
        if (raced is { } winner) return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(winner));

        await _notifier.DeliverAsync(submitted);

        return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(ticket.Id));
    }

    public async Task<Outcome<TicketDetailDto>> CreateOnBehalfAsync(CreateTicketOnBehalfRequest request, string? rawKey)
    {
        var (idempotencyKey, keyError) = TicketIdempotency.Check(rawKey);
        if (keyError is not null) return Outcome<TicketDetailDto>.Invalid(keyError);
        if (idempotencyKey is not null && await _idempotency.FindPreviousAsync(_currentUser.UserId!.Value, idempotencyKey) is { } previous)
            return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(previous));

        // A ticket made from an e-mail: asking again for the same e-mail (another key, a second click, a colleague) gives the ticket that e-mail already became,
        // not a second one and not a second copy of its files.
        var emailMessageId = string.IsNullOrWhiteSpace(request.EmailMessageId) ? null : request.EmailMessageId.Trim();
        Guid mailboxBranch = default;
        if (emailMessageId is not null)
        {
            if (_currentUser.DepartmentId is null) return Outcome<TicketDetailDto>.Invalid("Your account is not assigned to a branch, so it has no mailbox.");
            mailboxBranch = _currentUser.DepartmentId.Value;
            var already = await _db.EmailTicketMarks.AsNoTracking()
                .Where(m => m.DepartmentId == mailboxBranch && m.MessageId == emailMessageId && m.ConvertedTicketId != null)
                .Select(m => m.ConvertedTicketId).FirstOrDefaultAsync();
            if (already is { } existing) return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(existing));
        }

        // Only a client that exists can be chosen, and the choice is checked here, whatever a screen offered: the account has to be a client's, switched on,
        // and in a company that is switched on as well (a ticket for a switched-off firm would be work for nobody to see).
        var client = await _db.Users.FirstOrDefaultAsync(u => u.Id == request.ClientId && u.Role == UserRole.Client);
        if (client is null) return Outcome<TicketDetailDto>.NotFound("No client account found.");
        if (!client.IsActive) return Outcome<TicketDetailDto>.Invalid("This client's account is not active.");
        if (client.CompanyId is null) return Outcome<TicketDetailDto>.Invalid("This client is not linked to a company.");
        if (!await _db.Companies.AnyAsync(c => c.Id == client.CompanyId && c.IsActive))
            return Outcome<TicketDetailDto>.Invalid("This client's company is not active.");

        // Non-admin staff can only route a ticket into their own branch; moving it elsewhere later requires an explicit transfer.
        if (_currentUser.Role != UserRole.Admin && !_currentUser.DepartmentIds.Contains(request.DepartmentId))
            return Outcome<TicketDetailDto>.Invalid("You can only open tickets into your own branch.");
        if (HtmlText.IsBlank(request.Description)) return Outcome<TicketDetailDto>.Invalid("Please describe the problem.");

        var lookupError = await _routing.ValidateLookupsAsync(request.HelpTopicId, request.CategoryId, request.DepartmentId);
        if (lookupError is not null) return Outcome<TicketDetailDto>.Invalid(lookupError);

        var subBranchError = await _routing.ValidateSubBranchAsync(request.DepartmentId, request.SubBranchId);
        if (subBranchError is not null) return Outcome<TicketDetailDto>.Invalid(subBranchError);

        var assignee = await _db.Users.FirstOrDefaultAsync(u => u.Id == request.AssignedToUserId
            && (u.Role == UserRole.Employee || u.Role == UserRole.Admin) && u.IsActive);
        if (assignee is null) return Outcome<TicketDetailDto>.Invalid(TicketAssignment.NotAnAgent);
        var assigneeError = await _db.WhyNotAssignableAsync(assignee, request.DepartmentId, request.SubBranchId);
        if (assigneeError is not null) return Outcome<TicketDetailDto>.Invalid(assigneeError);

        var openedAtUtc = UtcNow;
        var (dueDateUtc, slaError) = await _routing.ResolveDueDateAsync(request.SlaPlanId, request.DueDateUtc, openedAtUtc);
        if (slaError is not null) return Outcome<TicketDetailDto>.Invalid(slaError);

        var ticket = new Ticket
        {
            TicketNumber = await _ticketNumberGenerator.NextAsync(),
            Title = request.Title,
            Description = _html.Sanitize(request.Description),
            ClientId = client.Id,
            CompanyId = client.CompanyId.Value,
            Status = TicketStatus.Open,
            Source = request.Source,
            HelpTopicId = request.HelpTopicId,
            DepartmentId = request.DepartmentId,
            SubBranchId = request.SubBranchId,
            SlaPlanId = request.SlaPlanId,
            Priority = request.Priority,
            DueDateUtc = dueDateUtc,
            CategoryId = request.CategoryId,
            OpenedByUserId = _currentUser.UserId,
            OpenedAtUtc = openedAtUtc
        };
        _db.Tickets.Add(ticket);
        _db.TicketAssignees.Add(new TicketAssignee { Ticket = ticket, UserId = assignee.Id, IsPrimary = true });

        var openedBy = await _db.Users.FirstAsync(u => u.Id == _currentUser.UserId);
        _db.TicketMessages.Add(new TicketMessage
        {
            Ticket = ticket,
            AuthorId = openedBy.Id,
            Type = MessageType.SystemEvent,
            BodyHtml = $"<p>Ticket opened by {FullName(openedBy)} and assigned to {FullName(assignee)}.</p>"
        });

        var opened = new TicketOpenedEvent(ticket, client, assignee);
        _db.Notifications.AddRange(_notifier.InApp(opened));
        _db.EmailOutbox.AddRange(_notifier.Emails(opened));

        // The e-mail's files and the "converted" mark join the ticket in the SAME save: either the ticket exists with its files and the e-mail is marked, or nothing
        // was saved (and the files that were stored are taken back). Reaching the mailbox can fail; then no ticket is made and the person simply tries again.
        IReadOnlyList<string> storedFiles = Array.Empty<string>();
        if (emailMessageId is not null)
            storedFiles = await _mailbox.StageAttachmentsAndMarkAsync(mailboxBranch, _currentUser.UserId!.Value, emailMessageId, ticket.Id);

        Guid? raced;
        try
        {
            raced = await _idempotency.SaveAsync(_currentUser.UserId!.Value, idempotencyKey, ticket.Id);
        }
        catch
        {
            await TakeBackAsync(storedFiles);
            throw;
        }
        if (raced is { } winner)
        {
            await TakeBackAsync(storedFiles); // the request that won made the ticket; these files belong to nothing
            return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(winner));
        }

        await _notifier.DeliverAsync(opened);

        return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(ticket.Id));
    }

    private async Task TakeBackAsync(IReadOnlyList<string> storedFiles)
    {
        foreach (var stored in storedFiles) await _fileStorage.DeleteAsync(stored, CancellationToken.None);
    }
}

using System.Net;
using Microsoft.EntityFrameworkCore;
using TicketSystemTech.Application.Common;
using TicketSystemTech.Application.Common.Interfaces;
using TicketSystemTech.Application.Tickets;
using TicketSystemTech.Domain.Entities;
using TicketSystemTech.Domain.Enums;
using TicketSystemTech.Domain.Workflow;
using TicketSystemTech.Infrastructure.Persistence;

namespace TicketSystemTech.Infrastructure.Services;

public class TicketAssignmentService : ITicketAssignmentService
{
    private static readonly TicketStatus[] LiveStatuses = TicketWorkflow.ActiveStatuses;

    private readonly AppDbContext _db;
    private readonly INotificationPublisher _publisher;

    private readonly TimeProvider _time;
    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    public TicketAssignmentService(AppDbContext db, INotificationPublisher publisher, TimeProvider time)
    {
        _time = time;
        _db = db;
        _publisher = publisher;
    }

    public async Task<int> ReleaseLiveTicketsAsync(Guid userId, string reason, Guid? actorUserId, IReadOnlyCollection<Guid>? onlyInBranches = null, CancellationToken ct = default)
    {
        var branches = onlyInBranches?.Select(b => (Guid?)b).ToList();
        var person = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (person is null) return 0;
        var personName = WebUtility.HtmlEncode(TicketSystemTech.Application.Common.PersonName.Of(person.FirstName, person.LastName, person.Role));

        var tickets = await _db.Tickets
            .Include(t => t.Assignees)
            .Where(t => LiveStatuses.Contains(t.Status) &&
                        t.Assignees.Any(a => a.UserId == userId) &&
                        (branches == null || branches.Contains(t.DepartmentId)))
            .ToListAsync(ct);
        if (tickets.Count == 0) return 0;

        // They stop working these tickets now: a session left running would keep counting after they have gone.
        await _db.EndRunningSessionsAsync(tickets.Select(t => t.Id).ToList(), userId, UtcNow, ct);

        var orphaned = new List<Ticket>();
        foreach (var ticket in tickets)
        {
            var wasPrimary = ticket.Assignees.Any(a => a.UserId == userId && a.IsPrimary);
            foreach (var assignment in ticket.Assignees.Where(a => a.UserId == userId).ToList())
                _db.TicketAssignees.Remove(assignment);

            // The same record as when somebody is taken off a ticket by hand, so that whoever follows the tickets from outside (the feed of events
            // of the integration API) learns of it: leaving the company is the commonest way of being taken off.
            _db.Audit(actorUserId, "TicketAssigneeRemoved", nameof(Ticket), ticket.Id, TicketAuditDetails.Removed(userId));

            if (wasPrimary)
            {
                // The one who has been on the ticket longest of the others still on it takes over, if there is one.
                var next = ticket.Assignees.Where(a => a.UserId != userId).OrderBy(a => a.AssignedAtUtc).FirstOrDefault();
                if (next is not null) next.IsPrimary = true;
            }

            var nobodyLeft = !ticket.Assignees.Any(a => a.UserId != userId);
            if (nobodyLeft) orphaned.Add(ticket);

            _db.TicketMessages.Add(new TicketMessage
            {
                TicketId = ticket.Id,
                AuthorId = actorUserId ?? userId,
                Type = MessageType.SystemEvent,
                BodyHtml = $"<p>{personName} was unassigned from this ticket ({WebUtility.HtmlEncode(reason)})" +
                           (nobodyLeft ? "; it currently has no assignee." : ".") + "</p>"
            });
        }

        // A ticket nobody owns is exactly the kind that gets forgotten: tell the active staff of its branch.
        var notifyByBranch = new Dictionary<Guid, List<Guid>>();
        foreach (var ticket in orphaned.Where(t => t.DepartmentId.HasValue))
        {
            var branchId = ticket.DepartmentId!.Value;
            if (!notifyByBranch.TryGetValue(branchId, out var staffIds))
            {
                staffIds = await _db.Users
                    .Where(u => u.Role == UserRole.Employee && u.IsActive && u.Id != userId)
                    .WorkingIn(_db, branchId)
                    .Select(u => u.Id)
                    .ToListAsync(ct);
                notifyByBranch[branchId] = staffIds;
            }

            foreach (var staffId in staffIds)
            {
                _db.Notifications.Add(new Notification
                {
                    UserId = staffId,
                    Type = NotificationType.TicketUnassigned,
                    Message = $"Ticket #{ticket.TicketNumber} has no assignee",
                    TicketId = ticket.Id
                });
            }
        }

        await _db.SaveChangesAsync(ct);

        foreach (var ticket in orphaned.Where(t => t.DepartmentId.HasValue))
            foreach (var staffId in notifyByBranch[ticket.DepartmentId!.Value])
                await _publisher.PushToUserAsync(staffId, PushEvents.TicketUnassigned, new { ticket.Id, ticket.TicketNumber, ticket.Title }, ct);

        return tickets.Count;
    }
}

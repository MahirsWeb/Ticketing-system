using Microsoft.EntityFrameworkCore;
using TicketSystemTech.Api.Contracts;
using TicketSystemTech.Api.Emails;
using TicketSystemTech.Api.Services;
using TicketSystemTech.Application.Common;
using TicketSystemTech.Application.Common.Interfaces;
using TicketSystemTech.Application.WorkTime;
using TicketSystemTech.Domain.Entities;
using TicketSystemTech.Domain.Enums;
using TicketSystemTech.Domain.Workflow;
using TicketSystemTech.Infrastructure.Persistence;
using TicketSystemTech.Infrastructure.Services;
using static TicketSystemTech.Api.Tickets.TicketHelpers;

namespace TicketSystemTech.Api.Tickets;

// A ticket can have any number of sessions (the morning and the afternoon are two). Everybody who is on the ticket (the person it is
// assigned to and the people added as help) logs their own time on it, and may change it. An administrator may log and change the time of
// anybody on it. Two people may work the ticket at the same moment; one person works one thing at a time.
public interface ITicketWorkSessionService
{
    /// <summary>Logs a stretch of work on the ticket: the sender's own if they are on it; an administrator may log it for anybody who is.</summary>
    Task<Outcome<TicketDetailDto>> AddAsync(Guid id, WorkSessionRequest request);

    /// <summary>Changes the times of a session. It stays with the person who did the work, whoever the ticket belongs to now.</summary>
    Task<Outcome<TicketDetailDto>> UpdateAsync(Guid id, Guid sessionId, WorkSessionRequest request);

    Task<Outcome<TicketDetailDto>> DeleteAsync(Guid id, Guid sessionId);
}

public sealed class TicketWorkSessionService : ITicketWorkSessionService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly ITicketQueries _queries;
    private readonly TimeProvider _time;
    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    public TicketWorkSessionService(AppDbContext db, ICurrentUserService currentUser, ITicketQueries queries, TimeProvider time)
    {
        _db = db;
        _currentUser = currentUser;
        _queries = queries;
        _time = time;
    }

    public async Task<Outcome<TicketDetailDto>> AddAsync(Guid id, WorkSessionRequest request)
    {
        var ticket = await _db.Tickets.FirstOrDefaultAsync(t => t.Id == id);
        if (ticket is null) return Outcome<TicketDetailDto>.NotFound();
        if (!TicketAccess.CanAccess(ticket, _currentUser)) return Outcome<TicketDetailDto>.Forbidden();
        var onTicket = await _db.TicketAssignees.AsNoTracking().Where(a => a.TicketId == id).ToListAsync();
        if (onTicket.Count == 0)
            return Outcome<TicketDetailDto>.Invalid("Assign the ticket to somebody before logging work time on it.");

        // Whose time it is: who was named; else the sender's own, if they are on the ticket; else (an administrator who is not on it) the person it is assigned to.
        var me = _currentUser.UserId!.Value;
        var workerId = request.UserId
            ?? (onTicket.Any(a => a.UserId == me) ? me : (onTicket.FirstOrDefault(a => a.IsPrimary) ?? onTicket[0]).UserId);
        // Everybody logs their own time; only an administrator logs it for somebody else (and only for somebody who is on the ticket).
        if (workerId != me && _currentUser.Role != UserRole.Admin) return Outcome<TicketDetailDto>.Forbidden();
        if (onTicket.All(a => a.UserId != workerId))
            return Outcome<TicketDetailDto>.Invalid("Work time can only be logged for a person who is on the ticket.");

        var started = AsUtc(request.StartedAtUtc!.Value);
        var ended = request.EndedAtUtc.HasValue ? AsUtc(request.EndedAtUtc.Value) : (DateTime?)null;
        var error = WorkSessionRules.Validate(started, ended, UtcNow, await OtherSessionsAsync(id, null, workerId))
            ?? WorkSessionRules.ValidateAgainstOtherWork(started, ended, await _db.OtherWorkOfAsync(workerId, id, null));
        if (error is not null) return Outcome<TicketDetailDto>.Invalid(error);

        var session = new TicketWorkSession { TicketId = id, UserId = workerId, StartedAtUtc = started, EndedAtUtc = ended };
        _db.TicketWorkSessions.Add(session);
        AuditWorkSession("WorkSessionAdded", id, session);
        await _db.SaveChangesAsync();

        return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(id));
    }

    public async Task<Outcome<TicketDetailDto>> UpdateAsync(Guid id, Guid sessionId, WorkSessionRequest request)
    {
        var ticket = await _db.Tickets.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (ticket is null) return Outcome<TicketDetailDto>.NotFound();
        if (!TicketAccess.CanAccess(ticket, _currentUser)) return Outcome<TicketDetailDto>.Forbidden();

        var session = await _db.TicketWorkSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.TicketId == id);
        if (session is null) return Outcome<TicketDetailDto>.NotFound();
        if (!await MayChangeSessionAsync(session)) return Outcome<TicketDetailDto>.Forbidden();

        var started = AsUtc(request.StartedAtUtc!.Value);
        var ended = request.EndedAtUtc.HasValue ? AsUtc(request.EndedAtUtc.Value) : (DateTime?)null;
        var error = WorkSessionRules.Validate(started, ended, UtcNow, await OtherSessionsAsync(id, sessionId, session.UserId))
            ?? WorkSessionRules.ValidateAgainstOtherWork(started, ended, await _db.OtherWorkOfAsync(session.UserId, id, null));
        if (error is not null) return Outcome<TicketDetailDto>.Invalid(error);

        var (wasStarted, wasEnded) = (session.StartedAtUtc, session.EndedAtUtc);
        session.StartedAtUtc = started;
        session.EndedAtUtc = ended;
        AuditWorkSession("WorkSessionChanged", id, session, (wasStarted, wasEnded));
        await _db.SaveChangesAsync();

        return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(id));
    }

    public async Task<Outcome<TicketDetailDto>> DeleteAsync(Guid id, Guid sessionId)
    {
        var ticket = await _db.Tickets.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (ticket is null) return Outcome<TicketDetailDto>.NotFound();
        if (!TicketAccess.CanAccess(ticket, _currentUser)) return Outcome<TicketDetailDto>.Forbidden();

        var session = await _db.TicketWorkSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.TicketId == id);
        if (session is null) return Outcome<TicketDetailDto>.NotFound();
        if (!await MayChangeSessionAsync(session)) return Outcome<TicketDetailDto>.Forbidden();

        _db.TicketWorkSessions.Remove(session);
        AuditWorkSession("WorkSessionDeleted", id, session);
        await _db.SaveChangesAsync();

        return Outcome<TicketDetailDto>.Ok(await _queries.BuildDetailAsync(id));
    }

    /// <summary>The time somebody logged is theirs: they may change it, and an Admin may. The person the ticket is assigned to changes their own time and
    /// nobody else's, and so does everybody added as help; a colleague who merely has access to the ticket may change none.</summary>
    private Task<bool> MayChangeSessionAsync(TicketWorkSession session) =>
        Task.FromResult(_currentUser.Role == UserRole.Admin || session.UserId == _currentUser.UserId);

    /// <summary>The other sessions of ONE person on the ticket: two people may work on it at the same time, the same person may not work it twice at once.</summary>
    private async Task<List<WorkSessionRules.Span>> OtherSessionsAsync(Guid ticketId, Guid? exceptSessionId, Guid workerId) =>
        await _db.TicketWorkSessions.AsNoTracking()
            .Where(s => s.TicketId == ticketId && s.UserId == workerId && s.Id != exceptSessionId)
            .Select(s => new WorkSessionRules.Span(s.Id, s.StartedAtUtc, s.EndedAtUtc))
            .ToListAsync();

    /// <summary>A change records what the session was as well as what it is now; an addition or a deletion records the session itself.</summary>
    private void AuditWorkSession(string action, Guid ticketId, TicketWorkSession session, (DateTime Started, DateTime? Ended)? was = null) =>
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = _currentUser.UserId,
            Action = action,
            EntityType = nameof(Ticket),
            EntityId = ticketId,
            Details = was is { } before
                ? WorkSessionAuditText.Changed(session.Id, session.UserId, before.Started, before.Ended, session.StartedAtUtc, session.EndedAtUtc)
                : WorkSessionAuditText.Of(session.Id, session.UserId, session.StartedAtUtc, session.EndedAtUtc)
        });
}

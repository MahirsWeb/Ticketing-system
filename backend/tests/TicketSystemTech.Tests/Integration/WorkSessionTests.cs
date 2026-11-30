using Microsoft.EntityFrameworkCore;
using TicketSystemTech.Domain.Entities;
using TicketSystemTech.Domain.Enums;

namespace TicketSystemTech.Tests.Integration;

/// <summary>
/// T-33: a ticket has any number of work sessions; they belong to the person it is assigned to; people added as extra
/// help log no time of their own and so never appear on a timeline for it. Each test makes (and afterwards removes)
/// tickets of its own, so the shared world the other tests rely on is left exactly as it was.
/// </summary>
[Collection(ApiCollection.Name)]
public class WorkSessionTests : IAsyncLifetime
{
    private readonly ApiWorld _world;
    private readonly List<Guid> _created = new();

    public WorkSessionTests(ApiWorld world) => _world = world;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_created.Count == 0) return;
        // Sessions, assignees, messages and knowledge-base chunks go with the ticket (cascade).
        await _world.Db(db => db.Tickets.Where(t => _created.Contains(t.Id)).ExecuteDeleteAsync());
    }

    private static DateTime Yesterday(int hour, int minute = 0) => DateTime.UtcNow.Date.AddDays(-1).AddHours(hour).AddMinutes(minute);

    private async Task<Guid> NewTicketAsync(Actor? mainWorker, params Actor[] helpers)
    {
        var ticket = new Ticket
        {
            TicketNumber = "WS-" + Guid.NewGuid().ToString("N")[..8],
            Title = "Work session test",
            Description = "<p>x</p>",
            ClientId = _world.CliX.Id,
            CompanyId = _world.CompanyId,
            Status = TicketStatus.InProgress,
            DepartmentId = _world.BranchA,
            OpenedAtUtc = DateTime.UtcNow.AddDays(-3),
            Priority = TicketPriority.Medium,
            Source = TicketSource.TicketSystem
        };
        if (mainWorker is not null) ticket.Assignees.Add(new TicketAssignee { UserId = mainWorker.Id, IsPrimary = true });
        foreach (var helper in helpers) ticket.Assignees.Add(new TicketAssignee { UserId = helper.Id });

        await _world.Db(async db =>
        {
            db.Tickets.Add(ticket);
            return await db.SaveChangesAsync();
        });
        _created.Add(ticket.Id);
        return ticket.Id;
    }

    private Task<ApiResponse> AddSession(Actor who, Guid ticketId, DateTime start, DateTime? end) =>
        _world.Post(who, $"/api/tickets/{ticketId}/work-sessions", new { startedAtUtc = start, endedAtUtc = end });

    private static List<System.Text.Json.JsonElement> Sessions(ApiResponse detail) =>
        detail.Json.GetProperty("workSessions").EnumerateArray().ToList();

    private Task<List<WorkSession>> StoredSessions(Guid ticketId) =>
        _world.Db(db => db.TicketWorkSessions.AsNoTracking().Where(s => s.TicketId == ticketId).OrderBy(s => s.StartedAtUtc)
            .Select(s => new WorkSession(s.Id, s.UserId, s.StartedAtUtc, s.EndedAtUtc)).ToListAsync());

    private sealed record WorkSession(Guid Id, Guid UserId, DateTime Start, DateTime? End);

    // ---------------- several sessions ----------------

    [SqlFact]
    public async Task A_ticket_can_have_several_sessions_and_none_overwrites_another()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);

        var morning = await AddSession(_world.EmpA1, ticket, Yesterday(9), Yesterday(10));
        var afternoon = await AddSession(_world.EmpA1, ticket, Yesterday(14), Yesterday(15, 30));
        var today = await AddSession(_world.EmpA1, ticket, DateTime.UtcNow.AddMinutes(-90), DateTime.UtcNow.AddMinutes(-30));

        Assert.Equal(200, morning.Code);
        Assert.Equal(200, afternoon.Code);
        Assert.Equal(200, today.Code);

        var stored = await StoredSessions(ticket);
        Assert.Equal(3, stored.Count);
        Assert.All(stored, s => Assert.Equal(_world.EmpA1.Id, s.UserId));

        // and the ticket shows them all, oldest first
        var detail = await _world.Get(_world.EmpA1, $"/api/tickets/{ticket}");
        Assert.Equal(3, Sessions(detail).Count);
        Assert.Equal(stored.Select(s => s.Id.ToString()), Sessions(detail).Select(s => s.GetProperty("id").GetString()!));
    }

    [SqlFact]
    public async Task An_old_style_pair_of_columns_no_longer_exists_in_the_answer()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);

        var detail = await _world.Get(_world.EmpA1, $"/api/tickets/{ticket}");

        Assert.False(detail.Json.TryGetProperty("workStartedAtUtc", out _));
        Assert.False(detail.Json.TryGetProperty("workEndedAtUtc", out _));
        Assert.Empty(Sessions(detail));
    }

    // ---------------- everybody on the ticket logs their own time ----------------

    [SqlFact]
    public async Task Everybody_on_the_ticket_logs_their_own_time_the_one_it_is_assigned_to_and_the_helper()
    {
        var ticket = await NewTicketAsync(_world.EmpA1, _world.EmpA2); // EmpA1 works it, EmpA2 helps

        Assert.Equal(200, (await AddSession(_world.EmpA2, ticket, Yesterday(9), Yesterday(10))).Code); // the helper types in their own
        Assert.Equal(200, (await AddSession(_world.EmpA1, ticket, Yesterday(9), Yesterday(10))).Code); // at the same time: two people may work one ticket together

        var stored = await StoredSessions(ticket);
        Assert.Equal(2, stored.Count);
        Assert.Contains(stored, s => s.UserId == _world.EmpA1.Id);
        Assert.Contains(stored, s => s.UserId == _world.EmpA2.Id);
    }

    [SqlFact]
    public async Task One_person_still_cannot_work_a_ticket_twice_at_the_same_moment()
    {
        var ticket = await NewTicketAsync(_world.EmpA1, _world.EmpA2);
        Assert.Equal(200, (await AddSession(_world.EmpA2, ticket, Yesterday(9), Yesterday(11))).Code);

        var overlapping = await AddSession(_world.EmpA2, ticket, Yesterday(10), Yesterday(12));

        Assert.Equal(400, overlapping.Code);
        Assert.Contains("overlaps", overlapping.Text);
    }

    [SqlFact]
    public async Task Somebody_who_is_not_on_the_ticket_cannot_log_time_on_it_but_an_administrator_logs_for_anybody_who_is()
    {
        var ticket = await NewTicketAsync(_world.EmpA1); // EmpA2 is a colleague of the branch, not on it

        Assert.Equal(403, (await AddSession(_world.EmpA2, ticket, Yesterday(9), Yesterday(10))).Code);
        Assert.Equal(403, (await _world.Post(_world.EmpA1, $"/api/tickets/{ticket}/work-sessions",
            new { startedAtUtc = Yesterday(9), endedAtUtc = Yesterday(10), userId = _world.EmpA2.Id })).Code); // nor does the main worker log for somebody else

        var forEmpA1 = await _world.Post(_world.Admin, $"/api/tickets/{ticket}/work-sessions",
            new { startedAtUtc = Yesterday(9), endedAtUtc = Yesterday(10), userId = _world.EmpA1.Id });
        var forStranger = await _world.Post(_world.Admin, $"/api/tickets/{ticket}/work-sessions",
            new { startedAtUtc = Yesterday(11), endedAtUtc = Yesterday(12), userId = _world.EmpA2.Id });

        Assert.Equal(200, forEmpA1.Code);
        Assert.Equal(400, forStranger.Code); // a person who is not on the ticket
        Assert.Equal(_world.EmpA1.Id, Assert.Single(await StoredSessions(ticket)).UserId);
    }

    [SqlFact]
    public async Task An_administrator_who_is_not_on_the_ticket_logs_for_the_person_it_is_assigned_to_when_nobody_is_named()
    {
        var ticket = await NewTicketAsync(_world.EmpA1, _world.EmpA2);

        Assert.Equal(200, (await AddSession(_world.Admin, ticket, Yesterday(9), Yesterday(10))).Code);

        Assert.Equal(_world.EmpA1.Id, Assert.Single(await StoredSessions(ticket)).UserId);
    }

    [SqlFact]
    public async Task An_administrator_on_the_ticket_logs_their_own_time_by_default()
    {
        var ticket = await NewTicketAsync(_world.EmpA1, _world.Admin);

        Assert.Equal(200, (await AddSession(_world.Admin, ticket, Yesterday(9), Yesterday(10))).Code);

        Assert.Equal(_world.Admin.Id, Assert.Single(await StoredSessions(ticket)).UserId);
    }

    [SqlFact]
    public async Task Everybody_changes_their_own_time_and_only_an_administrator_changes_anybody_elses()
    {
        var ticket = await NewTicketAsync(_world.EmpA1, _world.EmpA2);
        await AddSession(_world.EmpA2, ticket, Yesterday(9), Yesterday(10));
        var helpers = Assert.Single(await StoredSessions(ticket));
        string Url() => $"/api/tickets/{ticket}/work-sessions/{helpers.Id}";
        var body = new { startedAtUtc = Yesterday(9), endedAtUtc = Yesterday(11) };

        // the person the ticket is assigned to answers for the ticket, not for the hours of the person who helps
        Assert.Equal(403, (await _world.Send(_world.EmpA1, HttpMethod.Put, Url(), body)).Code);
        Assert.Equal(403, (await _world.Send(_world.EmpA1, HttpMethod.Delete, Url())).Code);
        Assert.Equal(200, (await _world.Send(_world.EmpA2, HttpMethod.Put, Url(), body)).Code);
        Assert.Equal(200, (await _world.Send(_world.Admin, HttpMethod.Put, Url(), new { startedAtUtc = Yesterday(9), endedAtUtc = Yesterday(10, 30) })).Code);
        Assert.Equal(_world.EmpA2.Id, Assert.Single(await StoredSessions(ticket)).UserId); // still the helper's time
    }

    [SqlFact]
    public async Task The_timeline_shows_the_ones_who_logged_time_on_the_ticket_and_not_a_helper_who_did_not()
    {
        var ticket = await NewTicketAsync(_world.EmpA1, _world.EmpA2);
        await AddSession(_world.EmpA1, ticket, Yesterday(9), Yesterday(10));
        var day = DateTime.UtcNow.Date.AddDays(-1).ToString("yyyy-MM-dd");

        var worker = await _world.Get(_world.EmpA1, $"/api/work-tasks/gantt?userId={_world.EmpA1.Id}&date={day}");
        var helper = await _world.Get(_world.EmpA1, $"/api/work-tasks/gantt?userId={_world.EmpA2.Id}&date={day}");

        Assert.Equal(200, worker.Code);
        var ticketBlocks = worker.Json.GetProperty("entries").EnumerateArray().Where(e => e.GetProperty("type").GetString() == "Ticket").ToList();
        Assert.Single(ticketBlocks);
        Assert.Equal(Yesterday(9), ticketBlocks[0].GetProperty("startedAtUtc").GetDateTime().ToUniversalTime());

        Assert.Equal(200, helper.Code);
        Assert.DoesNotContain(helper.Json.GetProperty("entries").EnumerateArray(), e => e.GetProperty("type").GetString() == "Ticket");
    }

    [SqlFact]
    public async Task A_ticket_nobody_logged_time_on_still_shows_for_its_main_worker_only()
    {
        var ticket = await NewTicketAsync(_world.EmpA1, _world.EmpA2); // opened three days ago, no session
        var day = DateTime.UtcNow.Date.AddDays(-1).ToString("yyyy-MM-dd");

        var worker = await _world.Get(_world.EmpA1, $"/api/work-tasks/gantt?userId={_world.EmpA1.Id}&date={day}");
        var helper = await _world.Get(_world.EmpA1, $"/api/work-tasks/gantt?userId={_world.EmpA2.Id}&date={day}");

        Assert.Contains(worker.Json.GetProperty("entries").EnumerateArray(), e => e.GetProperty("id").GetGuid() == ticket);
        Assert.DoesNotContain(helper.Json.GetProperty("entries").EnumerateArray(), e => e.GetProperty("id").GetGuid() == ticket);
    }

    // ---------------- what is refused ----------------

    [SqlFact]
    public async Task Overlaps_backwards_times_and_the_future_are_refused()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);
        Assert.Equal(200, (await AddSession(_world.EmpA1, ticket, Yesterday(9), Yesterday(11))).Code);

        Assert.Equal(400, (await AddSession(_world.EmpA1, ticket, Yesterday(10), Yesterday(12))).Code); // overlaps
        Assert.Equal(400, (await AddSession(_world.EmpA1, ticket, Yesterday(15), Yesterday(14))).Code); // ends before it starts
        Assert.Equal(400, (await AddSession(_world.EmpA1, ticket, DateTime.UtcNow.AddHours(3), null)).Code); // starts in the future
        Assert.Equal(200, (await AddSession(_world.EmpA1, ticket, Yesterday(11), Yesterday(12))).Code); // touching is fine

        Assert.Equal(2, (await StoredSessions(ticket)).Count);
    }

    [SqlFact]
    public async Task Only_one_session_can_be_running_at_a_time()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);
        Assert.Equal(200, (await AddSession(_world.EmpA1, ticket, DateTime.UtcNow.AddHours(-2), null)).Code);

        var second = await AddSession(_world.EmpA1, ticket, DateTime.UtcNow.AddHours(-1), null);

        Assert.Equal(400, second.Code);
        Assert.Contains("still running", second.Text);
    }

    [SqlFact]
    public async Task Time_cannot_be_logged_on_a_ticket_nobody_is_assigned_to()
    {
        var ticket = await NewTicketAsync(null);

        var response = await AddSession(_world.EmpA1, ticket, Yesterday(9), Yesterday(10));

        Assert.Equal(400, response.Code);
        Assert.Contains("Assign the ticket", response.Text);
    }

    // ---------------- changing and deleting ----------------

    // NOVO-DOM-06: the time somebody logged is theirs. A colleague who only has access to the ticket may not change or delete it.
    [SqlFact]
    public async Task A_colleague_who_is_neither_the_owner_nor_the_assignee_cannot_change_or_delete_a_session()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);
        await AddSession(_world.EmpA1, ticket, Yesterday(9), Yesterday(10));
        var session = Assert.Single(await StoredSessions(ticket));

        var changed = await _world.Send(_world.EmpA2, HttpMethod.Put, $"/api/tickets/{ticket}/work-sessions/{session.Id}",
            new { startedAtUtc = Yesterday(8), endedAtUtc = Yesterday(12) });
        var deleted = await _world.Send(_world.EmpA2, HttpMethod.Delete, $"/api/tickets/{ticket}/work-sessions/{session.Id}");

        Assert.Equal(403, changed.Code);
        Assert.Equal(403, deleted.Code);
        var kept = Assert.Single(await StoredSessions(ticket));
        Assert.Equal(Yesterday(9), kept.Start);
        Assert.Equal(Yesterday(10), kept.End);
    }

    // The person the ticket is assigned to NOW answers for the ticket, but not for the hours somebody else logged: only that person and an administrator change them.
    [SqlFact]
    public async Task The_person_the_ticket_is_assigned_to_now_cannot_correct_what_an_earlier_assignee_logged_but_an_administrator_can()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);
        await AddSession(_world.EmpA1, ticket, Yesterday(9), Yesterday(10));
        var session = Assert.Single(await StoredSessions(ticket));
        await _world.Db(async db =>
        {
            await db.TicketAssignees.Where(a => a.TicketId == ticket).ExecuteDeleteAsync();
            db.TicketAssignees.Add(new TicketAssignee { TicketId = ticket, UserId = _world.EmpA2.Id, IsPrimary = true });
            return await db.SaveChangesAsync();
        });

        var refused = await _world.Send(_world.EmpA2, HttpMethod.Put, $"/api/tickets/{ticket}/work-sessions/{session.Id}",
            new { startedAtUtc = Yesterday(9), endedAtUtc = Yesterday(11) });
        var changed = await _world.Send(_world.Admin, HttpMethod.Put, $"/api/tickets/{ticket}/work-sessions/{session.Id}",
            new { startedAtUtc = Yesterday(9), endedAtUtc = Yesterday(11) });

        Assert.Equal(403, refused.Code);
        Assert.True(changed.Code == 200, changed.Code + " " + changed.Text);
        Assert.Equal(_world.EmpA1.Id, Assert.Single(await StoredSessions(ticket)).UserId); // still the first person's time
    }

    [SqlFact]
    public async Task A_session_can_be_corrected_and_deleted_and_each_change_leaves_an_audit_row()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);
        await AddSession(_world.EmpA1, ticket, Yesterday(9), Yesterday(10));
        await AddSession(_world.EmpA1, ticket, Yesterday(14), Yesterday(15));
        var first = (await StoredSessions(ticket))[0];

        var corrected = await _world.Send(_world.Admin, HttpMethod.Put, $"/api/tickets/{ticket}/work-sessions/{first.Id}",
            new { startedAtUtc = Yesterday(8, 30), endedAtUtc = Yesterday(10, 15) });
        var clash = await _world.Send(_world.EmpA1, HttpMethod.Put, $"/api/tickets/{ticket}/work-sessions/{first.Id}",
            new { startedAtUtc = Yesterday(9), endedAtUtc = Yesterday(14, 30) });
        var removed = await _world.Send(_world.EmpA1, HttpMethod.Delete, $"/api/tickets/{ticket}/work-sessions/{first.Id}");

        Assert.Equal(200, corrected.Code);
        Assert.Equal(400, clash.Code);
        Assert.Equal(200, removed.Code);

        var remaining = await StoredSessions(ticket);
        Assert.Single(remaining);
        Assert.Equal(Yesterday(14), remaining[0].Start);
        Assert.Equal(_world.EmpA1.Id, remaining[0].UserId); // an Admin's correction did not take the session over

        var actions = await _world.Db(db => db.AuditLogs.AsNoTracking().Where(a => a.EntityId == ticket).Select(a => a.Action).ToListAsync());
        Assert.Contains("WorkSessionAdded", actions);
        Assert.Contains("WorkSessionChanged", actions);
        Assert.Contains("WorkSessionDeleted", actions);

        // a change keeps the old time beside the new one: 9:00-10:00 became 8:30-10:15
        var change = await _world.Db(db => db.AuditLogs.AsNoTracking().Where(a => a.EntityId == ticket && a.Action == "WorkSessionChanged").Select(a => a.Details).SingleAsync());
        var halves = change!.Split(" -> ");
        Assert.Equal(2, halves.Length);
        Assert.Contains(Yesterday(9).ToString("O")[..19], halves[0]);
        Assert.Contains(Yesterday(8, 30).ToString("O")[..19], halves[1]);
    }

    [SqlFact]
    public async Task A_session_id_from_another_ticket_is_not_found()
    {
        var mine = await NewTicketAsync(_world.EmpA1);
        var other = await NewTicketAsync(_world.EmpA1);
        await AddSession(_world.EmpA1, other, Yesterday(9), Yesterday(10));
        var foreign = (await StoredSessions(other))[0];

        Assert.Equal(404, (await _world.Send(_world.EmpA1, HttpMethod.Delete, $"/api/tickets/{mine}/work-sessions/{foreign.Id}")).Code);
        Assert.Equal(404, (await _world.Send(_world.EmpA1, HttpMethod.Put, $"/api/tickets/{mine}/work-sessions/{foreign.Id}", new { startedAtUtc = Yesterday(1) })).Code);
        Assert.Single(await StoredSessions(other));
    }

    // ---------------- work that stops without anybody pressing "end" ----------------

    [SqlFact]
    public async Task Closing_the_ticket_ends_a_running_session()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);
        await AddSession(_world.EmpA1, ticket, DateTime.UtcNow.AddHours(-2), null); // a running session counts as time entered

        var closed = await _world.Post(_world.EmpA1, $"/api/tickets/{ticket}/close", new { resolutionSummary = "done" });

        Assert.Equal(200, closed.Code);
        var session = Assert.Single(await StoredSessions(ticket));
        Assert.NotNull(session.End);
        Assert.InRange(session.End!.Value, DateTime.UtcNow.AddMinutes(-2), DateTime.UtcNow.AddMinutes(1));
    }

    [SqlFact]
    public async Task Taking_the_main_worker_off_hands_the_work_to_the_helper_and_keeps_the_history()
    {
        var ticket = await NewTicketAsync(_world.EmpA1, _world.EmpA2);
        await AddSession(_world.EmpA1, ticket, Yesterday(9), Yesterday(10));
        await AddSession(_world.EmpA1, ticket, DateTime.UtcNow.AddHours(-1), null); // running

        Assert.Equal(403, (await _world.Send(_world.EmpA2, HttpMethod.Delete, $"/api/tickets/{ticket}/assignees/{_world.EmpA1.Id}")).Code); // only an administrator takes somebody off
        var removed = await _world.Send(_world.Admin, HttpMethod.Delete, $"/api/tickets/{ticket}/assignees/{_world.EmpA1.Id}");
        Assert.Equal(200, removed.Code);

        var afterHandOver = await StoredSessions(ticket);
        Assert.Equal(2, afterHandOver.Count);
        Assert.All(afterHandOver, s => Assert.Equal(_world.EmpA1.Id, s.UserId)); // earlier work stays with who did it
        Assert.All(afterHandOver, s => Assert.NotNull(s.End)); // the running one was ended

        // the helper is now the main worker, and new time goes to them (from the hand-over on: the old session ended just now)
        Assert.Equal(200, (await AddSession(_world.EmpA2, ticket, DateTime.UtcNow.AddMinutes(1), null)).Code);
        var latest = (await StoredSessions(ticket)).Last();
        Assert.Equal(_world.EmpA2.Id, latest.UserId);
    }

    [SqlFact]
    public async Task Transferring_the_ticket_to_another_branch_ends_a_running_session()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);
        await AddSession(_world.EmpA1, ticket, DateTime.UtcNow.AddHours(-1), null);

        var moved = await _world.Post(_world.EmpA1, $"/api/tickets/{ticket}/transfer-branch", new { departmentId = _world.BranchB });

        Assert.Equal(200, moved.Code);
        Assert.NotNull(Assert.Single(await StoredSessions(ticket)).End);
    }

    [SqlFact]
    public async Task Deactivating_a_person_ends_their_running_sessions()
    {
        var leaver = await _world.CreateActorAsync("sessionleaver", UserRole.Employee, _world.BranchA, null);
        var ticket = await NewTicketAsync(leaver, _world.EmpA2);
        await AddSession(leaver, ticket, DateTime.UtcNow.AddHours(-1), null);

        var deactivated = await _world.Send(_world.Admin, HttpMethod.Patch, $"/api/users/{leaver.Id}/active", new { isActive = false });

        Assert.Equal(200, deactivated.Code);
        Assert.NotNull(Assert.Single(await StoredSessions(ticket)).End);
    }

    // ---------------- who sees them ----------------

    [SqlFact]
    public async Task The_client_never_sees_how_long_anybody_worked()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);
        await AddSession(_world.EmpA1, ticket, Yesterday(9), Yesterday(10));

        var asStaff = await _world.Get(_world.EmpA1, $"/api/tickets/{ticket}");
        var asClient = await _world.Get(_world.CliX, $"/api/tickets/{ticket}");

        Assert.Single(Sessions(asStaff));
        Assert.Equal(200, asClient.Code);
        Assert.Empty(Sessions(asClient));
    }

    [SqlFact]
    public async Task A_client_cannot_log_or_change_time()
    {
        var ticket = await NewTicketAsync(_world.EmpA1);

        Assert.Equal(403, (await AddSession(_world.CliX, ticket, Yesterday(9), Yesterday(10))).Code);
        Assert.Empty(await StoredSessions(ticket));
    }
}

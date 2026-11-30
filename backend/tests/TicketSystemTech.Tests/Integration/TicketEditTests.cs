using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TicketSystemTech.Domain.Entities;
using TicketSystemTech.Domain.Enums;

namespace TicketSystemTech.Tests.Integration;

/// <summary>
/// Correcting a ticket (staff, written in its feed), removing one (administrator only) and correcting a reply (its author, or an administrator).
/// Every ticket here is the test's own and is removed afterwards.
/// </summary>
[Collection(ApiCollection.Name)]
public class TicketEditTests : IAsyncLifetime
{
    private readonly ApiWorld _world;
    private readonly List<Guid> _tickets = new();

    public TicketEditTests(ApiWorld world) => _world = world;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (!_world.Available) return;
        await _world.Db(db => db.Tickets.Where(t => _tickets.Contains(t.Id)).ExecuteDeleteAsync());
    }

    private async Task<Guid> NewTicketAsync(TicketStatus status = TicketStatus.InProgress, Guid? branch = null)
    {
        var ticket = new Ticket
        {
            TicketNumber = "ED-" + Guid.NewGuid().ToString("N")[..8],
            Title = "Printer ne radi",
            Description = "<p>Ne štampa</p>",
            ClientId = _world.CliX.Id,
            CompanyId = _world.CompanyId,
            Status = status,
            DepartmentId = branch ?? _world.BranchA,
            OpenedAtUtc = status == TicketStatus.New ? null : DateTime.UtcNow.AddDays(-1),
            Priority = status == TicketStatus.New ? null : TicketPriority.Medium,
            Source = TicketSource.TicketSystem,
            ResolutionSummary = status == TicketStatus.Closed ? "fixed" : null,
            ClosedAtUtc = status == TicketStatus.Closed ? DateTime.UtcNow.AddHours(-1) : null
        };
        if (status != TicketStatus.New) ticket.Assignees.Add(new TicketAssignee { UserId = _world.EmpA1.Id, IsPrimary = true });
        await _world.Db(async db =>
        {
            db.Tickets.Add(ticket);
            return await db.SaveChangesAsync();
        });
        _tickets.Add(ticket.Id);
        return ticket.Id;
    }

    private static object Correction(string title = "Printer ne radi", string description = "<p>Ne štampa</p>", object? priority = null, object? dueDateUtc = null) =>
        new { title, description, priority, dueDateUtc };

    private static List<string> Feed(ApiResponse detail) =>
        detail.Json.GetProperty("messages").EnumerateArray()
            .Where(m => m.GetProperty("type").GetString() == "SystemEvent")
            .Select(m => m.GetProperty("bodyHtml").GetString()!).ToList();

    // ---------------- correcting a ticket ----------------

    [SqlFact]
    public async Task Staff_correct_a_ticket_and_the_correction_is_written_in_its_feed()
    {
        var id = await NewTicketAsync();

        var changed = await _world.Send(_world.EmpA1, HttpMethod.Put, $"/api/tickets/{id}", Correction("Printer ne štampa", "<p>Ne štampa ništa</p>", priority: "High"));

        Assert.Equal(200, changed.Code);
        Assert.Equal("Printer ne štampa", changed.Json.GetProperty("title").GetString());
        Assert.Equal("High", changed.Json.GetProperty("priority").GetString());
        var line = Assert.Single(Feed(changed));
        Assert.Contains("Ticket edited by empA1 Tester", line);
        Assert.Contains("title changed from <b>Printer ne radi</b> to <b>Printer ne štampa</b>", line);
        Assert.Contains("description changed", line);
        Assert.Contains("priority changed from <b>Medium</b> to <b>High</b>", line);
        Assert.Contains(await _world.Db(db => db.AuditLogs.Where(a => a.EntityId == id && a.Action == "TicketEdited").Select(a => a.Details!).ToListAsync()),
            d => d.Contains("Ne štampa</p>")); // what the description was is kept in the audit trail
    }

    [SqlFact]
    public async Task What_an_administrator_corrects_is_signed_as_the_administrator()
    {
        var id = await NewTicketAsync();

        var changed = await _world.Send(_world.Admin, HttpMethod.Put, $"/api/tickets/{id}", Correction("Drugi naslov"));

        Assert.Equal(200, changed.Code);
        Assert.Contains("Ticket edited by admin Tester (Admin)", Assert.Single(Feed(changed)));
    }

    [SqlFact]
    public async Task A_correction_that_changes_nothing_writes_nothing()
    {
        var id = await NewTicketAsync();

        var same = await _world.Send(_world.EmpA1, HttpMethod.Put, $"/api/tickets/{id}", Correction());

        Assert.Equal(200, same.Code);
        Assert.Empty(Feed(same));
        Assert.Empty(await _world.Db(db => db.AuditLogs.Where(a => a.EntityId == id && a.Action == "TicketEdited").ToListAsync()));
    }

    [SqlFact]
    public async Task A_new_ticket_has_no_priority_or_due_date_yet_and_a_correction_does_not_invent_them()
    {
        var id = await NewTicketAsync(TicketStatus.New);

        var changed = await _world.Send(_world.EmpA1, HttpMethod.Put, $"/api/tickets/{id}", Correction("Novi naslov", priority: "High", dueDateUtc: DateTime.UtcNow.AddDays(3)));

        // an employee of the branch reaches a ticket of it that is not opened yet only if it is routed to it (this one is)
        Assert.Equal(200, changed.Code);
        Assert.Equal("Novi naslov", changed.Json.GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, changed.Json.GetProperty("priority").ValueKind);
        Assert.Equal(JsonValueKind.Null, changed.Json.GetProperty("dueDateUtc").ValueKind);
    }

    [SqlFact]
    public async Task The_due_date_can_be_corrected_on_an_opened_ticket_and_is_recorded()
    {
        var id = await NewTicketAsync();
        var due = DateTime.UtcNow.AddDays(5);

        var changed = await _world.Send(_world.EmpA1, HttpMethod.Put, $"/api/tickets/{id}", Correction(dueDateUtc: due));

        Assert.Equal(200, changed.Code);
        Assert.Equal(due.Date, changed.Json.GetProperty("dueDateUtc").GetDateTime().ToUniversalTime().Date);
        Assert.Contains("due date changed", Assert.Single(Feed(changed)));
    }

    [SqlFact]
    public async Task A_title_and_a_description_are_needed_and_a_help_topic_that_does_not_exist_is_refused()
    {
        var id = await NewTicketAsync();

        Assert.Equal(400, (await _world.Send(_world.EmpA1, HttpMethod.Put, $"/api/tickets/{id}", Correction(title: "   "))).Code);
        Assert.Equal(400, (await _world.Send(_world.EmpA1, HttpMethod.Put, $"/api/tickets/{id}", Correction(description: "<p> </p>"))).Code);
        var topic = await _world.Send(_world.EmpA1, HttpMethod.Put, $"/api/tickets/{id}", new { title = "x", description = "<p>x</p>", helpTopicId = Guid.NewGuid() });
        Assert.Equal(400, topic.Code);
        Assert.Contains("Help topic", topic.Text);
    }

    [SqlFact]
    public async Task Only_staff_who_can_reach_the_ticket_correct_it()
    {
        var id = await NewTicketAsync();

        Assert.Equal(403, (await _world.Send(_world.CliX, HttpMethod.Put, $"/api/tickets/{id}", Correction("Hakovano"))).Code); // the client wrote it; they do not correct it here
        Assert.Equal(403, (await _world.Send(_world.EmpB1, HttpMethod.Put, $"/api/tickets/{id}", Correction("Hakovano"))).Code); // another branch
        Assert.Equal(404, (await _world.Send(_world.EmpA1, HttpMethod.Put, $"/api/tickets/{Guid.NewGuid()}", Correction())).Code);
        Assert.Equal("Printer ne radi", await _world.Db(db => db.Tickets.Where(t => t.Id == id).Select(t => t.Title).SingleAsync()));
    }

    // ---------------- removing a ticket ----------------

    [SqlFact]
    public async Task Only_an_administrator_removes_a_ticket_and_everything_of_it_goes()
    {
        var id = await NewTicketAsync();
        await _world.Db(async db =>
        {
            db.TicketMessages.Add(new TicketMessage { TicketId = id, AuthorId = _world.EmpA1.Id, Type = MessageType.Response, BodyHtml = "<p>odgovor</p>" });
            db.TicketWorkSessions.Add(new TicketWorkSession { TicketId = id, UserId = _world.EmpA1.Id, StartedAtUtc = new DateTime(2019, 1, 1, 8, 0, 0, DateTimeKind.Utc), EndedAtUtc = new DateTime(2019, 1, 1, 9, 0, 0, DateTimeKind.Utc) });
            db.Notifications.Add(new Notification { UserId = _world.EmpA1.Id, Type = NotificationType.NewTicket, Message = "for the deleted one", TicketId = id });
            db.EmailTicketMarks.Add(new EmailTicketMark { DepartmentId = _world.BranchA, MarkedByUserId = _world.EmpA1.Id, MessageId = "mail-" + id, IsMarked = true, ConvertedTicketId = id });
            return await db.SaveChangesAsync();
        });

        Assert.Equal(403, (await _world.Send(_world.EmpA1, HttpMethod.Delete, $"/api/tickets/{id}")).Code); // not even the one it is assigned to
        Assert.Equal(403, (await _world.Send(_world.CliX, HttpMethod.Delete, $"/api/tickets/{id}")).Code);
        Assert.True(await _world.Db(db => db.Tickets.AnyAsync(t => t.Id == id)));

        var removed = await _world.Send(_world.Admin, HttpMethod.Delete, $"/api/tickets/{id}");

        Assert.Equal(200, removed.Code);
        Assert.False(await _world.Db(db => db.Tickets.AnyAsync(t => t.Id == id)));
        Assert.False(await _world.Db(db => db.TicketMessages.AnyAsync(m => m.TicketId == id)));
        Assert.False(await _world.Db(db => db.TicketWorkSessions.AnyAsync(s => s.TicketId == id)));
        Assert.False(await _world.Db(db => db.TicketAssignees.AnyAsync(a => a.TicketId == id)));
        Assert.False(await _world.Db(db => db.Notifications.AnyAsync(n => n.TicketId == id)));
        Assert.Null(await _world.Db(db => db.EmailTicketMarks.Where(m => m.MessageId == "mail-" + id).Select(m => m.ConvertedTicketId).SingleAsync())); // the e-mail can be made into a ticket again
        var audit = Assert.Single(await _world.Db(db => db.AuditLogs.Where(a => a.EntityId == id && a.Action == "TicketDeleted").ToListAsync()));
        Assert.Equal(_world.Admin.Id, audit.UserId);
        Assert.Contains("Printer ne radi", audit.Details);
        Assert.Equal(404, (await _world.Get(_world.Admin, $"/api/tickets/{id}")).Code);
        Assert.Equal(404, (await _world.Send(_world.Admin, HttpMethod.Delete, $"/api/tickets/{id}")).Code);
    }

    // ---------------- correcting a reply ----------------

    private async Task<Guid> ReplyAsync(Guid ticket, Actor author, MessageType type = MessageType.Response, string body = "<p>Zamijenite toner</p>")
    {
        var message = new TicketMessage { TicketId = ticket, AuthorId = author.Id, Type = type, BodyHtml = body };
        await _world.Db(async db =>
        {
            db.TicketMessages.Add(message);
            return await db.SaveChangesAsync();
        });
        return message.Id;
    }

    private Task<ApiResponse> EditAsync(Actor who, Guid ticket, Guid message, string body) =>
        _world.Send(who, HttpMethod.Put, $"/api/tickets/{ticket}/messages/{message}", new { bodyHtml = body });

    [SqlFact]
    public async Task The_author_corrects_their_own_reply_and_it_says_so_afterwards()
    {
        var ticket = await NewTicketAsync();
        var reply = await ReplyAsync(ticket, _world.EmpA1);

        var edited = await EditAsync(_world.EmpA1, ticket, reply, "<p>Zamijenite toner (kod 123)</p>");

        Assert.Equal(200, edited.Code);
        Assert.Contains("kod 123", edited.Json.GetProperty("bodyHtml").GetString());
        Assert.NotEqual(JsonValueKind.Null, edited.Json.GetProperty("editedAtUtc").ValueKind);
        var audit = Assert.Single(await _world.Db(db => db.AuditLogs.Where(a => a.EntityId == ticket && a.Action == "TicketMessageEdited").ToListAsync()));
        Assert.Contains("Zamijenite toner</p>", audit.Details); // what it said before is kept
        var detail = await _world.Get(_world.CliX, $"/api/tickets/{ticket}");
        var shown = detail.Json.GetProperty("messages").EnumerateArray().Single(m => m.GetProperty("id").GetGuid() == reply);
        Assert.NotEqual(JsonValueKind.Null, shown.GetProperty("editedAtUtc").ValueKind); // the client is told too: nobody reads a changed text as the first one
        Assert.False(shown.GetProperty("canEdit").GetBoolean()); // and does not correct it
    }

    [SqlFact]
    public async Task A_colleague_does_not_correct_somebody_elses_reply_but_an_administrator_does()
    {
        var ticket = await NewTicketAsync();
        var reply = await ReplyAsync(ticket, _world.EmpA1);

        Assert.Equal(403, (await EditAsync(_world.EmpA2, ticket, reply, "<p>tuđe</p>")).Code);
        Assert.Equal(200, (await EditAsync(_world.Admin, ticket, reply, "<p>ispravio administrator</p>")).Code);

        Assert.Equal("<p>ispravio administrator</p>", await _world.Db(db => db.TicketMessages.Where(m => m.Id == reply).Select(m => m.BodyHtml).SingleAsync()));
        Assert.Equal(_world.Admin.Id, await _world.Db(db => db.TicketMessages.Where(m => m.Id == reply).Select(m => m.EditedByUserId).SingleAsync()));
    }

    [SqlFact]
    public async Task What_a_client_wrote_and_what_the_system_wrote_is_never_corrected()
    {
        var ticket = await NewTicketAsync();
        var fromClient = await ReplyAsync(ticket, _world.CliX);
        var system = await ReplyAsync(ticket, _world.EmpA1, MessageType.SystemEvent, "<p>Ticket closed.</p>");

        Assert.Equal(403, (await EditAsync(_world.Admin, ticket, fromClient, "<p>izmijenjeno</p>")).Code);
        Assert.Equal(403, (await EditAsync(_world.CliX, ticket, fromClient, "<p>izmijenjeno</p>")).Code);
        Assert.Equal(403, (await EditAsync(_world.Admin, ticket, system, "<p>izmijenjeno</p>")).Code);
    }

    [SqlFact]
    public async Task A_note_is_corrected_like_a_reply_and_an_empty_text_or_a_closed_ticket_is_refused()
    {
        var ticket = await NewTicketAsync();
        var note = await ReplyAsync(ticket, _world.EmpA1, MessageType.InternalNote, "<p>interno</p>");

        Assert.Equal(200, (await EditAsync(_world.EmpA1, ticket, note, "<p>interno, dopunjeno</p>")).Code);
        Assert.Equal(400, (await EditAsync(_world.EmpA1, ticket, note, "<p> </p>")).Code);

        var closed = await NewTicketAsync(TicketStatus.Closed);
        var oldReply = await ReplyAsync(closed, _world.EmpA1);
        var refused = await EditAsync(_world.Admin, closed, oldReply, "<p>kasno</p>");
        Assert.Equal(400, refused.Code);
        Assert.Contains("closed", refused.Text);
    }

    [SqlFact]
    public async Task The_same_text_again_is_not_a_correction()
    {
        var ticket = await NewTicketAsync();
        var reply = await ReplyAsync(ticket, _world.EmpA1);

        var same = await EditAsync(_world.EmpA1, ticket, reply, "<p>Zamijenite toner</p>");

        Assert.Equal(200, same.Code);
        Assert.Equal(JsonValueKind.Null, same.Json.GetProperty("editedAtUtc").ValueKind);
        Assert.Empty(await _world.Db(db => db.AuditLogs.Where(a => a.EntityId == ticket && a.Action == "TicketMessageEdited").ToListAsync()));
    }

    // ---------------- closing needs time ----------------

    [SqlFact]
    public async Task A_ticket_is_not_closed_before_some_work_time_is_entered_and_a_running_session_counts()
    {
        var id = await NewTicketAsync();

        var refused = await _world.Post(_world.EmpA1, $"/api/tickets/{id}/close", new { resolutionSummary = "gotovo" });
        Assert.Equal(400, refused.Code);
        Assert.Contains("work time", refused.Text);

        Assert.Equal(200, (await _world.Post(_world.EmpA1, $"/api/tickets/{id}/work-sessions", new { startedAtUtc = DateTime.UtcNow.AddMinutes(-30), endedAtUtc = (DateTime?)null })).Code);
        Assert.Equal(200, (await _world.Post(_world.EmpA1, $"/api/tickets/{id}/close", new { resolutionSummary = "gotovo" })).Code);
    }
}

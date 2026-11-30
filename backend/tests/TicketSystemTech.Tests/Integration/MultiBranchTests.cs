using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TicketSystemTech.Domain.Entities;
using TicketSystemTech.Domain.Enums;

namespace TicketSystemTech.Tests.Integration;

/// <summary>
/// An employee can work in more than one branch, and an administrator can be put on a ticket like an employee. Each test makes the people it changes
/// (the shared ones in the seeded world stay as they were) and removes the tickets it made.
/// </summary>
[Collection(ApiCollection.Name)]
public class MultiBranchTests : IAsyncLifetime
{
    private readonly ApiWorld _world;
    private readonly List<Guid> _tickets = new();

    public MultiBranchTests(ApiWorld world) => _world = world;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (!_world.Available) return;
        await _world.Db(db => db.Tickets.Where(t => _tickets.Contains(t.Id)).ExecuteDeleteAsync());
    }

    private async Task<Guid> NewTicketAsync(Guid branch, TicketStatus status = TicketStatus.InProgress, Actor? worker = null)
    {
        var ticket = new Ticket
        {
            TicketNumber = "MB-" + Guid.NewGuid().ToString("N")[..8],
            Title = "Multi branch " + Guid.NewGuid().ToString("N")[..6],
            Description = "<p>x</p>",
            ClientId = _world.CliX.Id,
            CompanyId = _world.CompanyId,
            Status = status,
            DepartmentId = branch,
            OpenedAtUtc = DateTime.UtcNow.AddDays(-1),
            Priority = TicketPriority.Medium,
            Source = TicketSource.TicketSystem
        };
        if (worker is not null) ticket.Assignees.Add(new TicketAssignee { UserId = worker.Id, IsPrimary = true });
        await _world.Db(async db =>
        {
            db.Tickets.Add(ticket);
            return await db.SaveChangesAsync();
        });
        _tickets.Add(ticket.Id);
        return ticket.Id;
    }

    /// <summary>A new employee of branch A who is also in branch B.</summary>
    private async Task<Actor> InBothAsync(string key)
    {
        var person = await _world.CreateActorAsync(key, UserRole.Employee, _world.BranchA, null);
        await _world.Db(async db =>
        {
            db.UserBranches.Add(new UserBranch { UserId = person.Id, DepartmentId = _world.BranchB });
            return await db.SaveChangesAsync();
        });
        _world.ForgetCachedStatus(person);
        return person;
    }

    // ---------------- reaching the tickets of both ----------------

    [SqlFact]
    public async Task An_employee_of_two_branches_reaches_the_tickets_of_both_and_nobody_elses()
    {
        var both = await InBothAsync("multiAB1");
        var inA = await NewTicketAsync(_world.BranchA);
        var inB = await NewTicketAsync(_world.BranchB);
        var other = await _world.Db(async db =>
        {
            var third = new Department { Name = "Branch C " + Guid.NewGuid().ToString("N")[..6], Email = $"c{Guid.NewGuid():N}@authz.test" };
            db.Departments.Add(third);
            await db.SaveChangesAsync();
            return third.Id;
        });
        var inC = await NewTicketAsync(other);

        try
        {
            Assert.Equal(200, (await _world.Get(both, $"/api/tickets/{inA}")).Code);
            Assert.Equal(200, (await _world.Get(both, $"/api/tickets/{inB}")).Code);
            Assert.Equal(403, (await _world.Get(both, $"/api/tickets/{inC}")).Code);

            var listed = (await _world.Get(both, "/api/tickets?pageSize=100")).Values("id", "items");
            Assert.Contains(inA.ToString(), listed);
            Assert.Contains(inB.ToString(), listed);
            Assert.DoesNotContain(inC.ToString(), listed);

            // the numbers of the menu follow the same rule
            var counts = (await _world.Get(both, "/api/tickets/counts")).Json;
            var single = (await _world.Get(_world.EmpA2, "/api/tickets/counts")).Json;
            Assert.True(counts.GetProperty("total").GetInt32() > single.GetProperty("total").GetInt32());
        }
        finally
        {
            await _world.Db(db => db.Tickets.Where(t => t.DepartmentId == other).ExecuteDeleteAsync());
            await _world.Db(db => db.Departments.Where(d => d.Id == other).ExecuteDeleteAsync());
        }
    }

    [SqlFact]
    public async Task Somebody_who_is_only_in_one_branch_does_not_reach_the_other()
    {
        var inB = await NewTicketAsync(_world.BranchB);

        Assert.Equal(403, (await _world.Get(_world.EmpA2, $"/api/tickets/{inB}")).Code);
        Assert.DoesNotContain(inB.ToString(), (await _world.Get(_world.EmpA2, "/api/tickets?pageSize=100")).Values("id", "items"));
    }

    [SqlFact]
    public async Task A_person_added_to_a_branch_can_be_put_on_its_tickets_and_the_colleagues_there_see_them()
    {
        var both = await InBothAsync("multiAB2");
        var inB = await NewTicketAsync(_world.BranchB, worker: _world.EmpB1);

        // EmpB1 works the ticket and adds the newcomer as help
        var added = await _world.Post(_world.EmpB1, $"/api/tickets/{inB}/assignees", new { userId = both.Id });

        Assert.Equal(200, added.Code);
        Assert.Contains(both.Id.ToString(), added.Json.GetProperty("assignees").EnumerateArray().Select(a => a.GetProperty("userId").GetString()));
        // and the people of branch B can find them among the staff they see
        var seenByB = (await _world.Get(_world.EmpB1, "/api/users?role=Employee")).Values("id");
        Assert.Contains(both.Id.ToString(), seenByB);
    }

    [SqlFact]
    public async Task Somebody_who_is_not_in_the_branch_of_the_ticket_cannot_be_put_on_it()
    {
        var inB = await NewTicketAsync(_world.BranchB, worker: _world.EmpB1);

        var refused = await _world.Post(_world.Admin, $"/api/tickets/{inB}/assignees", new { userId = _world.EmpA2.Id });

        Assert.Equal(400, refused.Code);
        Assert.Contains("branch", refused.Text);
    }

    // ---------------- giving and taking branches ----------------

    private Task<ApiResponse> UpdateAsync(Actor person, object body) => _world.Send(_world.Admin, HttpMethod.Put, $"/api/users/{person.Id}", body);

    [SqlFact]
    public async Task An_administrator_gives_an_employee_another_branch_and_it_takes_effect_without_signing_in_again()
    {
        var person = await _world.CreateActorAsync("multiAB3", UserRole.Employee, _world.BranchA, null);
        var inB = await NewTicketAsync(_world.BranchB);
        Assert.Equal(403, (await _world.Get(person, $"/api/tickets/{inB}")).Code);

        var updated = await UpdateAsync(person, new
        {
            firstName = person.Key,
            lastName = "Tester",
            role = "Employee",
            departmentId = _world.BranchA,
            extraBranches = new[] { new { departmentId = _world.BranchB } }
        });
        _world.ForgetCachedStatus(person); // the status is cached for a few seconds; the request that changed it does this in the application

        Assert.Equal(200, updated.Code);
        Assert.Equal(200, (await _world.Get(person, $"/api/tickets/{inB}")).Code);
        var shown = (await _world.Get(_world.Admin, $"/api/users/{person.Id}")).Json;
        var extra = Assert.Single(shown.GetProperty("extraBranches").EnumerateArray());
        Assert.Equal(_world.BranchB, extra.GetProperty("departmentId").GetGuid());
        Assert.Equal("Branch B", extra.GetProperty("departmentName").GetString());
    }

    [SqlFact]
    public async Task Leaving_one_of_the_branches_takes_the_person_off_its_tickets_and_leaves_them_the_others()
    {
        var both = await InBothAsync("multiAB4");
        var inA = await NewTicketAsync(_world.BranchA, worker: both);
        var inB = await NewTicketAsync(_world.BranchB, worker: both);

        var updated = await UpdateAsync(both, new { firstName = both.Key, lastName = "Tester", role = "Employee", departmentId = _world.BranchA, extraBranches = Array.Empty<object>() });

        Assert.Equal(200, updated.Code);
        Assert.Contains(both.Id, await _world.Db(db => db.TicketAssignees.Where(a => a.TicketId == inA).Select(a => a.UserId).ToListAsync())); // still theirs
        Assert.DoesNotContain(both.Id, await _world.Db(db => db.TicketAssignees.Where(a => a.TicketId == inB).Select(a => a.UserId).ToListAsync())); // released
        Assert.False(await _world.Db(db => db.UserBranches.AnyAsync(b => b.UserId == both.Id)));
    }

    [SqlFact]
    public async Task Leaving_nothing_asked_leaves_the_other_branches_as_they_are()
    {
        var both = await InBothAsync("multiAB5");

        var updated = await UpdateAsync(both, new { firstName = "Novo", lastName = "Ime", role = "Employee", departmentId = _world.BranchA }); // nothing said about other branches

        Assert.Equal(200, updated.Code);
        Assert.True(await _world.Db(db => db.UserBranches.AnyAsync(b => b.UserId == both.Id && b.DepartmentId == _world.BranchB)));
    }

    [SqlFact]
    public async Task The_other_branches_are_checked_the_main_one_is_not_listed_again_and_none_twice()
    {
        var person = await _world.CreateActorAsync("multiAB6", UserRole.Employee, _world.BranchA, null);

        var again = await UpdateAsync(person, new { firstName = "A", lastName = "B", role = "Employee", departmentId = _world.BranchA, extraBranches = new[] { new { departmentId = _world.BranchA } } });
        var twice = await UpdateAsync(person, new { firstName = "A", lastName = "B", role = "Employee", departmentId = _world.BranchA, extraBranches = new[] { new { departmentId = _world.BranchB }, new { departmentId = _world.BranchB } } });
        var nowhere = await UpdateAsync(person, new { firstName = "A", lastName = "B", role = "Employee", departmentId = _world.BranchA, extraBranches = new[] { new { departmentId = Guid.NewGuid() } } });

        Assert.Equal(400, again.Code);
        Assert.Equal(400, twice.Code);
        Assert.Equal(400, nowhere.Code);
        Assert.False(await _world.Db(db => db.UserBranches.AnyAsync(b => b.UserId == person.Id)));
    }

    [SqlFact]
    public async Task A_new_employee_can_be_made_with_other_branches_and_a_branch_with_people_added_to_it_is_not_deleted()
    {
        var branch = await _world.Db(async db =>
        {
            var created = new Department { Name = "Privremena " + Guid.NewGuid().ToString("N")[..6], Email = $"p{Guid.NewGuid():N}@authz.test" };
            db.Departments.Add(created);
            await db.SaveChangesAsync();
            return created.Id;
        });
        var email = $"newbie{Guid.NewGuid():N}@authz.test"[..28] + "@authz.test";
        var created = await _world.Post(_world.Admin, "/api/users/employees", new
        {
            firstName = "Nova",
            lastName = "Osoba",
            email,
            role = "Employee",
            departmentId = _world.BranchA,
            extraBranches = new[] { new { departmentId = branch } }
        });
        Assert.Equal(200, created.Code);

        var refused = await _world.Send(_world.Admin, HttpMethod.Delete, $"/api/departments/{branch}");

        Assert.Equal(400, refused.Code);
        Assert.Contains("staff member", refused.Text);
        var id = created.Json.GetProperty("userId").GetGuid();
        await _world.Db(async db =>
        {
            await db.UserBranches.Where(b => b.UserId == id).ExecuteDeleteAsync();
            await db.Departments.Where(d => d.Id == branch).ExecuteDeleteAsync();
            await db.Users.Where(u => u.Id == id).ExecuteDeleteAsync();
            return 0;
        });
    }

    // ---------------- an administrator on a ticket ----------------

    [SqlFact]
    public async Task An_administrator_can_be_put_on_a_ticket_of_any_branch_and_is_named_as_one()
    {
        var inB = await NewTicketAsync(_world.BranchB, worker: _world.EmpB1);

        var added = await _world.Post(_world.Admin, $"/api/tickets/{inB}/assignees", new { userId = _world.Admin.Id });

        Assert.Equal(200, added.Code);
        var names = added.Json.GetProperty("assignees").EnumerateArray().Select(a => a.GetProperty("name").GetString()).ToList();
        Assert.Contains("admin Tester (Admin)", names);
        var feed = added.Json.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("bodyHtml").GetString()!).Last();
        Assert.Contains("admin Tester (Admin) added as an assignee by admin Tester (Admin)", feed);
    }

    [SqlFact]
    public async Task An_administrator_can_open_a_ticket_and_take_it_themselves()
    {
        var ticket = await _world.Db(async db =>
        {
            var t = new Ticket
            {
                TicketNumber = "MB-" + Guid.NewGuid().ToString("N")[..8],
                Title = "Za administratora",
                Description = "<p>x</p>",
                ClientId = _world.CliX.Id,
                CompanyId = _world.CompanyId,
                Status = TicketStatus.New,
                DepartmentId = _world.BranchA,
                Source = TicketSource.TicketSystem
            };
            db.Tickets.Add(t);
            await db.SaveChangesAsync();
            return t.Id;
        });
        _tickets.Add(ticket);
        var (topic, sla) = await _world.Db(async db => (
            await db.HelpTopics.Where(h => h.IsActive).Select(h => h.Id).FirstOrDefaultAsync(),
            await db.SlaPlans.Where(s => s.IsActive).Select(s => s.Id).FirstOrDefaultAsync()));
        if (topic == Guid.Empty || sla == Guid.Empty)
        {
            (topic, sla) = await _world.Db(async db =>
            {
                var h = new HelpTopic { Name = "MB topic " + Guid.NewGuid().ToString("N")[..6] };
                var s = new SlaPlan { Name = "MB plan " + Guid.NewGuid().ToString("N")[..6], ResolutionTimeHours = 8 };
                db.AddRange(h, s);
                await db.SaveChangesAsync();
                return (h.Id, s.Id);
            });
        }

        var opened = await _world.Post(_world.Admin, $"/api/tickets/{ticket}/open", new
        {
            source = "TicketSystem",
            helpTopicId = topic,
            departmentId = _world.BranchA,
            slaPlanId = sla,
            priority = "Medium",
            assignedToUserId = _world.Admin.Id
        });

        Assert.True(opened.Code == 200, opened.Code + " " + opened.Text);
        Assert.Equal("admin Tester (Admin)", opened.Json.GetProperty("assignedToName").GetString());
        // and an administrator who works a ticket logs their own time on it, like anybody
        Assert.Equal(200, (await _world.Post(_world.Admin, $"/api/tickets/{ticket}/work-sessions", new { startedAtUtc = DateTime.UtcNow.AddHours(-3), endedAtUtc = DateTime.UtcNow.AddHours(-2) })).Code);
        Assert.Equal(_world.Admin.Id, await _world.Db(db => db.TicketWorkSessions.Where(s => s.TicketId == ticket).Select(s => s.UserId).SingleAsync()));
        // the shortcut "Assigned to me" counts it
        Assert.True((await _world.Get(_world.Admin, "/api/tickets/counts")).Json.GetProperty("mine").GetInt32() >= 1);
    }

    [SqlFact]
    public async Task Who_adds_and_who_removes_a_person_from_a_ticket()
    {
        var inA = await NewTicketAsync(_world.BranchA, worker: _world.EmpA1);

        // a colleague who is not on the ticket cannot add anybody; the one it is assigned to can; so can an administrator
        Assert.Equal(403, (await _world.Post(_world.EmpA2, $"/api/tickets/{inA}/assignees", new { userId = _world.EmpA2.Id })).Code);
        var third = await InBothAsync("multiAB7");
        Assert.Equal(200, (await _world.Post(_world.EmpA1, $"/api/tickets/{inA}/assignees", new { userId = _world.EmpA2.Id })).Code);
        Assert.Equal(200, (await _world.Post(_world.Admin, $"/api/tickets/{inA}/assignees", new { userId = third.Id })).Code);

        // only an administrator takes somebody off, not the one it is assigned to and not the person themselves
        Assert.Equal(403, (await _world.Send(_world.EmpA1, HttpMethod.Delete, $"/api/tickets/{inA}/assignees/{_world.EmpA2.Id}")).Code);
        Assert.Equal(403, (await _world.Send(_world.EmpA2, HttpMethod.Delete, $"/api/tickets/{inA}/assignees/{_world.EmpA2.Id}")).Code);
        Assert.Equal(200, (await _world.Send(_world.Admin, HttpMethod.Delete, $"/api/tickets/{inA}/assignees/{_world.EmpA2.Id}")).Code);
    }

    [SqlFact]
    public async Task The_list_can_be_sorted_by_client_company_and_who_has_it_and_a_closed_period_is_of_the_closing_day()
    {
        var closedToday = await NewTicketAsync(_world.BranchA, TicketStatus.Closed, _world.EmpA1);
        await _world.Db(db => db.Tickets.Where(t => t.Id == closedToday).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.ClosedAtUtc, DateTime.UtcNow).SetProperty(t => t.CreatedAt, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc))));
        var from = DateTime.UtcNow.Date.ToString("O");
        var to = DateTime.UtcNow.Date.AddDays(1).ToString("O");

        foreach (var sort in new[] { "client", "company", "assigned", "status", "closedAt" })
        {
            var sorted = await _world.Get(_world.Admin, $"/api/tickets?sortBy={sort}&sortDir=desc&pageSize=100");
            Assert.True(sorted.Code == 200, sort + ": " + sorted.Code + " " + sorted.Text);
        }

        // made long ago, closed today: found by the day it was closed, not by the day it was made
        var byClosing = (await _world.Get(_world.Admin, $"/api/tickets?status=Closed&dateBy=closed&createdFrom={Uri.EscapeDataString(from)}&createdTo={Uri.EscapeDataString(to)}&pageSize=100")).Values("id", "items");
        var byCreation = (await _world.Get(_world.Admin, $"/api/tickets?status=Closed&createdFrom={Uri.EscapeDataString(from)}&createdTo={Uri.EscapeDataString(to)}&pageSize=100")).Values("id", "items");
        Assert.Contains(closedToday.ToString(), byClosing);
        Assert.DoesNotContain(closedToday.ToString(), byCreation);
    }
}

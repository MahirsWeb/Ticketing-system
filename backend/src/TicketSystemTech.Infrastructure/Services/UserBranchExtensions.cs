using Microsoft.EntityFrameworkCore;
using TicketSystemTech.Domain.Entities;
using TicketSystemTech.Domain.Enums;
using TicketSystemTech.Domain.Workflow;
using TicketSystemTech.Infrastructure.Identity;
using TicketSystemTech.Infrastructure.Persistence;

namespace TicketSystemTech.Infrastructure.Services;

/// <summary>
/// An employee works in the branch on their account and in any others they were added to (<see cref="UserBranch"/>). Everything that asks
/// "who is in this branch" or "which tickets may this person reach" goes through these, so the answer is the same everywhere.
/// </summary>
public static class UserBranchExtensions
{
    /// <summary>The people who work in this branch: those whose account is in it, and those who were added to it.</summary>
    public static IQueryable<ApplicationUser> WorkingIn(this IQueryable<ApplicationUser> users, AppDbContext db, Guid branchId) =>
        users.Where(u => u.DepartmentId == branchId || db.UserBranches.Any(b => b.UserId == u.Id && b.DepartmentId == branchId));

    /// <summary>The people who work in at least one of these branches.</summary>
    public static IQueryable<ApplicationUser> WorkingInAnyOf(this IQueryable<ApplicationUser> users, AppDbContext db, IReadOnlyCollection<Guid> branchIds)
    {
        var ids = branchIds.Select(id => (Guid?)id).ToList(); // a concrete list becomes one parameter of the query
        var plain = branchIds.ToList();
        return users.Where(u => ids.Contains(u.DepartmentId) || db.UserBranches.Any(b => b.UserId == u.Id && plain.Contains(b.DepartmentId)));
    }

    /// <summary>The tickets that are in one of these branches. A ticket in none (not routed yet) is in none of them.</summary>
    public static IQueryable<Ticket> InBranches(this IQueryable<Ticket> tickets, IReadOnlyCollection<Guid> branchIds)
    {
        var ids = branchIds.Select(id => (Guid?)id).ToList();
        return tickets.Where(t => ids.Contains(t.DepartmentId));
    }

    /// <summary>The tasks that are in one of these branches.</summary>
    public static IQueryable<WorkTask> InBranches(this IQueryable<WorkTask> tasks, IReadOnlyCollection<Guid> branchIds)
    {
        var ids = branchIds.Select(id => (Guid?)id).ToList();
        return tasks.Where(t => ids.Contains(t.DepartmentId));
    }

    /// <summary>Every branch the person works in (the one on the account first, then the others) with their sub-branch in each.</summary>
    public static async Task<List<(Guid DepartmentId, Guid? SubBranchId)>> BranchesOfAsync(this AppDbContext db, ApplicationUser user, CancellationToken ct = default)
    {
        var all = new List<(Guid, Guid?)>();
        if (user.DepartmentId is { } home) all.Add((home, user.SubBranchId));
        var extra = await db.UserBranches.AsNoTracking().Where(b => b.UserId == user.Id).Select(b => new { b.DepartmentId, b.SubBranchId }).ToListAsync(ct);
        all.AddRange(extra.Where(b => all.All(a => a.Item1 != b.DepartmentId)).Select(b => (b.DepartmentId, b.SubBranchId)));
        return all;
    }

    /// <summary>
    /// Why this person cannot work on a ticket in this branch (and sub-branch), or null if they can. An administrator can be put on any ticket: they
    /// are not tied to a branch. An employee must work in the ticket's branch, in any of theirs, and in its sub-branch when it has one.
    /// </summary>
    public static async Task<string?> WhyNotAssignableAsync(this AppDbContext db, ApplicationUser user, Guid? ticketDepartmentId, Guid? ticketSubBranchId, CancellationToken ct = default)
    {
        if (user.Role == UserRole.Admin) return null;

        var mine = await db.BranchesOfAsync(user, ct);
        var inThatBranch = mine.Where(b => b.DepartmentId == ticketDepartmentId).Select(b => ((Guid?)b.DepartmentId, b.SubBranchId)).FirstOrDefault();
        return TicketAssignment.Check(inThatBranch.Item1, inThatBranch.SubBranchId, ticketDepartmentId, ticketSubBranchId);
    }

    /// <summary>Whether the person may be put on a ticket at all: an active employee, or an active administrator (who can do everything an employee can).</summary>
    public static bool CanWorkTickets(this ApplicationUser user) => user.IsActive && user.Role is UserRole.Employee or UserRole.Admin;
}

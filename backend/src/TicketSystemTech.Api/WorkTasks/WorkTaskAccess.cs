using TicketSystemTech.Application.Common.Interfaces;
using TicketSystemTech.Domain.Entities;
using TicketSystemTech.Domain.Enums;

namespace TicketSystemTech.Api.WorkTasks;

/// <summary>Who may reach a task: Admin everywhere, an employee in the branches they work in.</summary>
public static class WorkTaskAccess
{
    public static bool CanAccess(WorkTask task, ICurrentUserService user) =>
        user.Role == UserRole.Admin || (task.DepartmentId is { } branch && user.DepartmentIds.Contains(branch));
}

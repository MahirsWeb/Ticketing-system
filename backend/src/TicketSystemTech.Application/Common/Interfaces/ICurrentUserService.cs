using TicketSystemTech.Domain.Enums;

namespace TicketSystemTech.Application.Common.Interfaces;

public interface ICurrentUserService
{
    Guid? UserId { get; }
    UserRole? Role { get; }
    Guid? CompanyId { get; }
    /// <summary>The branch on the person's account: their home branch (the mailbox they read, where a ticket they open starts). Null for an administrator and a client.</summary>
    Guid? DepartmentId { get; }

    /// <summary>
    /// Every branch the person works in: the one on the account first, then the others they were added to. This is what decides which tickets,
    /// tasks and colleagues an employee may reach. Empty for an administrator (who reaches every branch) and for a client.
    /// </summary>
    IReadOnlyList<Guid> DepartmentIds { get; }
    bool IsAuthenticated { get; }
}

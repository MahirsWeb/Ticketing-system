namespace TicketSystemTech.Domain.Entities;

/// <summary>
/// A branch an employee works in besides the one on their account. The account keeps the first one (it is the "home" branch: it
/// decides the mailbox they read and where a ticket they open starts), and this list holds the others, so that an employee can be
/// in as many branches as the work needs. A branch with sub-branches needs the person's sub-branch in it, the same as on the account.
/// </summary>
public class UserBranch
{
    public Guid UserId { get; set; }
    public Guid DepartmentId { get; set; }
    public Department? Department { get; set; }

    /// <summary>The person's sub-branch in this branch; set when the branch has sub-branches, as on the account itself.</summary>
    public Guid? SubBranchId { get; set; }
}

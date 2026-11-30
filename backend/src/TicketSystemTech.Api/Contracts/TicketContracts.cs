using System.ComponentModel.DataAnnotations;
using TicketSystemTech.Domain.Enums;

namespace TicketSystemTech.Api.Contracts;

/// <summary>Ceiling for a rich-text body in characters. Bodies carry pasted screenshots as base64, so this is generous (about
/// 5 MB of text), but it is a limit: the columns are nvarchar(max) and nothing else bounded what one request could store.</summary>
public static class Limits
{
    public const int HtmlBody = 5_000_000;
    public const int ResolutionSummary = 20_000;
}

public record CreateTicketRequest(
    [Required, MaxLength(300)] string Title,
    [Required, MaxLength(Limits.HtmlBody)] string Description,
    [Required] Guid DepartmentId
);

/// <summary>Staff creates + opens a ticket in one step on behalf of a client who reported the issue verbally (e.g. by phone).</summary>
public record CreateTicketOnBehalfRequest(
    [Required] Guid ClientId, // The client the ticket is for: an account that exists, is active and belongs to an active company (the server checks it, not only the screen).
    [Required, MaxLength(300)] string Title,
    [Required, MaxLength(Limits.HtmlBody)] string Description,
    [Required] TicketSource Source,
    [Required] Guid HelpTopicId,
    [Required] Guid DepartmentId,
    Guid? SubBranchId, // Required if the selected branch has sub-branches defined.
    [Required] Guid SlaPlanId,
    [Required] TicketPriority Priority,
    DateTime? DueDateUtc,
    [Required] Guid AssignedToUserId,
    Guid? CategoryId, // Internal-only classification, staff/Admin — never shown to the client.
    string? EmailMessageId = null // The e-mail of the branch's connected mailbox this ticket is made from: the ticket, the e-mail's files and the "converted" mark are saved as one.
);

public record OpenTicketRequest(
    [Required] TicketSource Source,
    [Required] Guid HelpTopicId,
    [Required] Guid DepartmentId,
    Guid? SubBranchId, // Required if the selected branch has sub-branches defined.
    [Required] Guid SlaPlanId,
    [Required] TicketPriority Priority,
    DateTime? DueDateUtc,
    [Required] Guid AssignedToUserId,
    Guid? CategoryId // Internal-only classification, staff/Admin — never shown to the client.
);

public record CloseTicketRequest(
    [Required, MaxLength(Limits.ResolutionSummary)] string ResolutionSummary
);

/// <summary>
/// A correction of a ticket by staff. Title and description are always sent (what they are now). The rest is changed only when it is sent: a field left out stays as it is.
/// Priority and due date belong to an opened ticket; a new one has none yet.
/// </summary>
public record UpdateTicketRequest(
    [Required, MaxLength(300)] string Title,
    [Required, MaxLength(Limits.HtmlBody)] string Description,
    TicketPriority? Priority,
    DateTime? DueDateUtc,
    Guid? HelpTopicId,
    Guid? CategoryId // Internal-only classification, staff/Admin.
);

/// <summary>The new text of a reply or note that its author (or an administrator) is correcting.</summary>
public record EditTicketMessageRequest(
    [Required, MaxLength(Limits.HtmlBody)] string BodyHtml
);

public record AddTicketMessageRequest(
    [Required] MessageType Type,
    [Required, MaxLength(Limits.HtmlBody)] string BodyHtml
);

public record ChangeTicketStatusRequest(
    [Required] TicketStatus Status
);

public record AddTicketAssigneeRequest(
    [Required] Guid UserId
);

/// <summary>One stretch of work on a ticket. No end means it is still running. <c>UserId</c> is whose work it is: left out, it is the sender's own
/// (or, for an administrator who is not on the ticket, the person it is assigned to); an administrator may name anybody on the ticket.</summary>
public record WorkSessionRequest(
    [Required] DateTime? StartedAtUtc,
    DateTime? EndedAtUtc,
    Guid? UserId = null
);

public record TicketListItem(
    Guid Id,
    string TicketNumber,
    string Title,
    string Status,
    string? Priority,
    string CompanyName,
    Guid ClientId,
    string ClientName,
    string? AssignedToName,
    DateTime CreatedAt,
    DateTime? DueDateUtc,
    DateTime? ClosedAtUtc,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? SubBranchId,
    string? SubBranchName
);

public record TransferTicketBranchRequest(
    [Required] Guid DepartmentId,
    Guid? SubBranchId // Required if the destination branch has sub-branches defined.
);

public record PagedResult<T>(List<T> Items, int Page, int PageSize, int TotalCount);

public record TicketCountsDto(int Total, int New, int Opened, int Closed, int Mine);

public record TicketAttachmentDto(Guid Id, string FileName, string FileUrl, long FileSizeBytes, string ContentType, DateTime CreatedAt);

public record TicketMessageDto(
    Guid Id,
    string Type,
    string BodyHtml,
    Guid AuthorId,
    string AuthorName,
    DateTime CreatedAt,
    List<TicketAttachmentDto> Attachments,
    DateTime? EditedAtUtc = null, // when the text was last corrected; null while it is as first written
    bool CanEdit = false // whether the person asking may correct this entry (its author, or an administrator, on a ticket that is not closed)
);

public record TicketAssigneeDto(Guid UserId, string Name);

/// <summary>A stretch of work, by the person who did it. Staff only: the client never sees how long anybody worked.</summary>
public record TicketWorkSessionDto(Guid Id, Guid UserId, string UserName, DateTime StartedAtUtc, DateTime? EndedAtUtc);

public record TicketDetailDto(
    Guid Id,
    string TicketNumber,
    string Title,
    string Description,
    string Status,
    Guid ClientId,
    string ClientName,
    string? ClientEmail,
    string? ClientPhoneNumber,
    Guid CompanyId,
    string CompanyName,
    string? Source,
    Guid? HelpTopicId,
    string? HelpTopicName,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? SubBranchId,
    string? SubBranchName,
    Guid? SlaPlanId,
    string? SlaPlanName,
    string? Priority,
    DateTime? DueDateUtc,
    Guid? CategoryId, // Both null when the requester is a Client — internal-only field.
    string? CategoryName,
    Guid? AssignedToUserId,
    string? AssignedToName,
    List<TicketAssigneeDto> Assignees,
    List<TicketWorkSessionDto> WorkSessions,
    DateTime? OpenedAtUtc,
    DateTime? ClosedAtUtc,
    string? ResolutionSummary,
    DateTime CreatedAt,
    List<TicketAttachmentDto> Attachments,
    List<TicketMessageDto> Messages
);

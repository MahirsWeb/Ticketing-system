using TicketSystemTech.Domain.Common;
using TicketSystemTech.Domain.Enums;

namespace TicketSystemTech.Domain.Entities;

/// <summary>A single chat entry on a ticket — either a client-visible Response or a staff-only InternalNote.</summary>
public class TicketMessage : BaseEntity
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }

    public Guid AuthorId { get; set; }
    public MessageType Type { get; set; }
    public string BodyHtml { get; set; } = string.Empty;

    /// <summary>When the text of this entry was last corrected, and by whom; empty while it is as it was first written. A staff reply may be corrected
    /// by its author and by an administrator, and the screen says so next to it: nobody reads a changed text as the original.</summary>
    public DateTime? EditedAtUtc { get; set; }
    public Guid? EditedByUserId { get; set; }

    public ICollection<TicketAttachment> Attachments { get; set; } = new List<TicketAttachment>();
}

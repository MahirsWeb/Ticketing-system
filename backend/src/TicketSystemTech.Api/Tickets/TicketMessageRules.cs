using TicketSystemTech.Application.Common.Interfaces;
using TicketSystemTech.Domain.Entities;
using TicketSystemTech.Domain.Enums;
using TicketSystemTech.Infrastructure.Identity;

namespace TicketSystemTech.Api.Tickets;

/// <summary>Who may correct what was written in a ticket. One place, so the screen's button and the server's answer cannot disagree.</summary>
public static class TicketMessageRules
{
    /// <summary>
    /// A reply or a note written by staff (an employee or an administrator) can be corrected by its author, and by an administrator. A client's words are
    /// never changed by anybody, the events the system writes are not text anybody wrote, and a ticket that is closed is history: it is reopened first.
    /// </summary>
    public static bool MayEdit(TicketMessage message, ApplicationUser author, ICurrentUserService me, bool closedTicket)
    {
        if (closedTicket) return false;
        if (message.Type == MessageType.SystemEvent) return false;
        if (author.Role == UserRole.Client) return false;
        return me.Role == UserRole.Admin || (me.Role == UserRole.Employee && me.UserId == message.AuthorId);
    }
}

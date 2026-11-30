using TicketSystemTech.Domain.Enums;

namespace TicketSystemTech.Application.Common;

/// <summary>
/// How a person is written wherever the application names who did something on a ticket. An administrator can do everything an employee can, so
/// when one opens a ticket, replies, takes work or logs time, the line says so: "Sadina Šabanović (Admin)". Nobody has to guess in which role someone acted.
/// </summary>
public static class PersonName
{
    public const string AdminSuffix = " (Admin)";

    public static string Of(string firstName, string lastName, UserRole role) =>
        role == UserRole.Admin ? $"{firstName} {lastName}{AdminSuffix}" : $"{firstName} {lastName}";
}

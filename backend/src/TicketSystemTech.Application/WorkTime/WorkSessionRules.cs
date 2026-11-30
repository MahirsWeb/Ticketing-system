namespace TicketSystemTech.Application.WorkTime;

/// <summary>What makes a logged work session acceptable. Kept free of the database so it can be tested on plain values.</summary>
public static class WorkSessionRules
{
    /// <summary>Browsers and servers disagree about the time by a little; a session that "starts" a few minutes ahead is not an error.</summary>
    public static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);

    /// <summary>A session already stored on the same ticket (<paramref name="EndedAtUtc"/> null = still running).</summary>
    public sealed record Span(Guid Id, DateTime StartedAtUtc, DateTime? EndedAtUtc);

    /// <summary>
    /// Returns why the session cannot be saved, or null if it can. <paramref name="others"/> are the ticket's other sessions
    /// (leave out the one being edited). <paramref name="longest"/>, when given, caps how long one finished session may be; <paramref name="subject"/> is
    /// the word used in the messages ("ticket" or "task").
    /// <paramref name="others"/> are the sessions of the SAME person on the same ticket: one person works a ticket at a time, so an overlap would be
    /// counted twice. That also means a person has at most one running session on a ticket. Two people on the same ticket may work at the same time.
    /// </summary>
    public static string? Validate(DateTime startedAtUtc, DateTime? endedAtUtc, DateTime nowUtc, IEnumerable<Span> others,
        TimeSpan? longest = null, string subject = "ticket")
    {
        if (endedAtUtc is { } end && end <= startedAtUtc)
            return "The end of a work session must be after its start.";
        if (startedAtUtc > nowUtc + ClockTolerance)
            return "A work session cannot start in the future.";
        if (endedAtUtc is { } endsAt && endsAt > nowUtc + ClockTolerance)
            return "A work session cannot end in the future.";

        if (longest is { } limit && endedAtUtc is { } finished && finished - startedAtUtc > limit)
            return $"A work session cannot last longer than {limit.TotalHours:0} hours. Split it into several sessions.";

        var newEnd = endedAtUtc ?? DateTime.MaxValue;
        foreach (var other in others)
        {
            var otherEnd = other.EndedAtUtc ?? DateTime.MaxValue;
            if (startedAtUtc < otherEnd && other.StartedAtUtc < newEnd)
                return other.EndedAtUtc is null
                    ? $"Another work session on this {subject} is still running. End it first."
                    : $"This overlaps another work session on the same {subject}.";
        }
        return null;
    }

    /// <summary>
    /// A person works on one thing at a time: a session may not overlap any other session of the same person on ANOTHER ticket or
    /// task (the ones on the same ticket or task are held to <see cref="Validate"/>). Otherwise the same hour is counted for two
    /// pieces of work, in the timeline and in the Excel export. <paramref name="otherWork"/> are those other sessions.
    /// </summary>
    public static string? ValidateAgainstOtherWork(DateTime startedAtUtc, DateTime? endedAtUtc, IEnumerable<Span> otherWork)
    {
        var newEnd = endedAtUtc ?? DateTime.MaxValue;
        foreach (var other in otherWork)
        {
            var otherEnd = other.EndedAtUtc ?? DateTime.MaxValue;
            if (startedAtUtc < otherEnd && other.StartedAtUtc < newEnd)
                return other.EndedAtUtc is null
                    ? "A work session is still running on another ticket or task. End it first."
                    : "This overlaps your work on another ticket or task.";
        }
        return null;
    }

    /// <summary>Total time of the finished sessions plus, for a running one, the time up to <paramref name="nowUtc"/>.</summary>
    public static TimeSpan Total(IEnumerable<Span> sessions, DateTime nowUtc) =>
        sessions.Aggregate(TimeSpan.Zero, (sum, s) =>
        {
            var end = s.EndedAtUtc ?? nowUtc;
            return end > s.StartedAtUtc ? sum + (end - s.StartedAtUtc) : sum;
        });
}

namespace Deck.Core.Notes;

/// <summary>When reminders are due. Times are what the clock on the wall shows, so 9:00 stays 9:00 when the clocks change.</summary>
public static class Reminders
{
    public static Note Set(Note note, DateTime start, Repeat repeat)
    {
        while (repeat == Repeat.Weekdays && start.DayOfWeek is (DayOfWeek.Saturday or DayOfWeek.Sunday))
            start = start.AddDays(1);
        return note with { Start = start, Due = start, Repeat = repeat, SnoozedUntil = null, IsDone = false };
    }

    /// <summary>Changes the time of day only, so a monthly 31st stays the 31st even while a shorter month is next.</summary>
    public static Note SetTime(Note note, TimeSpan time) =>
        note with { Start = note.Start?.Date + time, Due = note.Due?.Date + time, SnoozedUntil = null, IsDone = false };

    /// <summary>Stays true until it is done or snoozed, so nothing missed is lost.</summary>
    public static bool IsDue(Note note, DateTimeOffset now) =>
        note is { Due: { } due, IsDone: false, DeletedAt: null }
        && (note.SnoozedUntil is { } until ? now >= until : now.DateTime >= due);

    /// <summary>Goes on to the next time that is still to come, or finishes.</summary>
    public static Note Done(Note note, DateTimeOffset now)
    {
        var after = note.Due > now.DateTime ? note.Due.Value : now.DateTime;
        var next = note.Start is { } start ? Next(start, note.Repeat, after) : null;
        return note with { Due = next ?? note.Due, IsDone = next is null, SnoozedUntil = null };
    }

    public static Note Snooze(Note note, DateTimeOffset until) => note with { SnoozedUntil = until };

    private static DateTime? Next(DateTime start, Repeat repeat, DateTime after)
    {
        try
        {
            var days = Math.Max(0, (after - start).Days);
            var months = Math.Max(0, (after.Year - start.Year) * 12 + after.Month - start.Month);
            switch (repeat)
            {
                case Repeat.Daily: return First(n => start.AddDays(days + n));
                case Repeat.Weekly: return First(n => start.AddDays((days / 7 + n) * 7));
                // Always counted from the start, so a 31st returns after a short month.
                case Repeat.Monthly: return First(n => start.AddMonths(months + n));
                case Repeat.Yearly: return First(n => start.AddYears(months / 12 + n));
                case Repeat.Weekdays:
                    var day = First(n => start.AddDays(days + n));
                    while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                        day = day.AddDays(1);
                    return day;
                default: return null;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // There is no date after the last one.
            return null;
        }

        DateTime First(Func<int, DateTime> occurrence)
        {
            var n = 0;
            while (occurrence(n) <= after)
                n++;
            return occurrence(n);
        }
    }
}

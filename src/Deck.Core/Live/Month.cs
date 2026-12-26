namespace Deck.Core.Live;

/// <summary>The days a month calendar shows.</summary>
public static class Month
{
    /// <summary>Six whole weeks that hold the month, so the calendar keeps its height.</summary>
    public static IReadOnlyList<DateOnly> Days(int year, int month, DayOfWeek firstDay)
    {
        // Counted from the first day of all time, because the weeks at either end of it have days that do not exist.
        var first = new DateOnly(year, month, 1).DayNumber;
        var start = first - ((int)new DateOnly(year, month, 1).DayOfWeek - (int)firstDay + 7) % 7;
        return [.. Enumerable.Range(start, 42).Where(n => n >= DateOnly.MinValue.DayNumber && n <= DateOnly.MaxValue.DayNumber).Select(DateOnly.FromDayNumber)];
    }
}

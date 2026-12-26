namespace Deck.Modules.MouseMover;

/// <summary>The days and hours a tool may work. A time that passes midnight belongs to the day it started.</summary>
public sealed record ActiveHours(IReadOnlySet<DayOfWeek> Days, TimeSpan From, TimeSpan Until)
{
    public bool Includes(DateTime local)
    {
        var time = local.TimeOfDay;
        var today = Days.Contains(local.DayOfWeek);
        if (From == Until)
            return today;
        return From < Until
            ? today && time >= From && time < Until
            : (today && time >= From) || (time < Until && Days.Contains(local.AddDays(-1).DayOfWeek));
    }
}

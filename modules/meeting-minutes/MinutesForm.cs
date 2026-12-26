using System.Globalization;

namespace Deck.Modules.MeetingMinutes;

/// <summary>What the panel's form makes a meeting from.</summary>
public static class MinutesForm
{
    public static Meeting? Make(string name, DateOnly date, bool fullDay, string from, string to, out string? problem)
    {
        problem = null;
        name = name.Trim();
        if (name.Length == 0)
            problem = "Name the meeting first.";
        else if (fullDay)
            return new(name, date, null, null);
        else if (!Time(from, out var start) || !Time(to, out var end))
            problem = "Write the times like 09:30.";
        else if (end <= start)
            problem = "The meeting must end after it starts.";
        else
            return new(name, date, start, end);
        return null;
    }

    private static bool Time(string text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm", "H.mm", "HHmm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
}

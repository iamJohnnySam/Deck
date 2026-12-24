using Deck.Core.Edge;

namespace Deck.Core.Notes;

/// <summary>Keeps notes where they can be reached when monitors change.</summary>
public static class NotePlacement
{
    private const int Reach = 60;
    private const int BarHeight = 24;

    /// <summary>Returns the place unchanged if enough of the note's top bar shows, or else one fully on a screen.</summary>
    public static PixelRect Fit(PixelRect wanted, IReadOnlyList<MonitorInfo> monitors)
    {
        if (monitors.Count == 0 || monitors.Any(m => Reachable(wanted, m.WorkArea)))
            return wanted;

        var area = (monitors.FirstOrDefault(m => m.Bounds.Contains(new(wanted.X, wanted.Y)))
            ?? monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0]).WorkArea;
        var width = Math.Min(wanted.Width, area.Width);
        var height = Math.Min(wanted.Height, area.Height);
        return new(Math.Clamp(wanted.X, area.X, area.Right - width), Math.Clamp(wanted.Y, area.Y, area.Bottom - height), width, height);
    }

    private static bool Reachable(PixelRect note, PixelRect area) =>
        Math.Min(note.Right, area.Right) - Math.Max(note.X, area.X) >= Reach
        && note.Y >= area.Y && note.Y + BarHeight <= area.Bottom;
}

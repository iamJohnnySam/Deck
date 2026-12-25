namespace Deck.Core.Edge;

/// <summary>Decides when a pointer resting on a monitor's edge should open the toolbar.</summary>
public sealed class EdgeTrigger
{
    private const int BandPixels = 2;
    private const int MaxDrift = 8;

    private string? monitorId;
    private int anchor;
    private TimeSpan? restingSince;
    private bool blocked;

    /// <summary>Returns a monitor id once per rest, or null. Pass only monitors where the trigger is allowed.</summary>
    public string? Update(PixelPoint p, bool buttonDown, TimeSpan now, IReadOnlyList<MonitorInfo> monitors, EdgeOptions o)
    {
        var monitor = monitors.FirstOrDefault(m => m.Bounds.Contains(p));
        if (monitor is null || !InBand(p, monitor.Bounds, o.Side))
        {
            monitorId = null;
            blocked = false;
            return null;
        }

        if (monitor.Id != monitorId)
        {
            blocked = false;
            Restart(monitor.Id, Along(p, o.Side), now);
        }

        // Someone using a scrollbar or dragging is not asking for the toolbar, even if they pause after letting go.
        blocked |= buttonDown;
        if (blocked)
            return null;

        if (!InZone(p, monitor, o))
        {
            restingSince = null;
            return null;
        }

        if (restingSince is null || Math.Abs(Along(p, o.Side) - anchor) > MaxDrift)
            Restart(monitor.Id, Along(p, o.Side), now);

        if (now - restingSince < o.Dwell)
            return null;

        blocked = true;
        return monitor.Id;
    }

    private void Restart(string id, int along, TimeSpan now)
    {
        monitorId = id;
        anchor = along;
        restingSince = now;
    }

    private static int Along(PixelPoint p, Side side) => side.IsLevel() ? p.X : p.Y;

    private static bool InBand(PixelPoint p, PixelRect b, Side side) => side switch
    {
        Side.Left => p.X < b.X + BandPixels,
        Side.Right => p.X >= b.Right - BandPixels,
        Side.Top => p.Y < b.Y + BandPixels,
        _ => p.Y >= b.Bottom - BandPixels,
    };

    private static bool InZone(PixelPoint p, MonitorInfo monitor, EdgeOptions o)
    {
        var (area, work) = (monitor.Bounds, monitor.WorkArea);
        var (start, length, first, end) = o.Side.IsLevel() ? (area.X, area.Width, work.X, work.Right) : (area.Y, area.Height, work.Y, work.Bottom);

        // The corner beside the taskbar belongs to Windows, and the toolbar does not reach it.
        var along = Along(p, o.Side);
        if (along < first || along >= end)
            return false;
        var position = (along - start) / (double)length;
        return position >= o.ZoneStart && position <= o.ZoneEnd;
    }
}

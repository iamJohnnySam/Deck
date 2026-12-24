namespace Deck.Core.Edge;

/// <summary>Decides when a pointer resting on a monitor's edge should open the toolbar.</summary>
public sealed class EdgeTrigger
{
    private const int BandPixels = 2;
    private const int MaxVerticalDrift = 8;

    private string? monitorId;
    private int anchorY;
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
            Restart(monitor.Id, p, now);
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

        if (restingSince is null || Math.Abs(p.Y - anchorY) > MaxVerticalDrift)
            Restart(monitor.Id, p, now);

        if (now - restingSince < o.Dwell)
            return null;

        blocked = true;
        return monitor.Id;
    }

    private void Restart(string id, PixelPoint p, TimeSpan now)
    {
        monitorId = id;
        anchorY = p.Y;
        restingSince = now;
    }

    private static bool InBand(PixelPoint p, PixelRect b, Side side) =>
        side == Side.Left ? p.X < b.X + BandPixels : p.X >= b.Right - BandPixels;

    private static bool InZone(PixelPoint p, MonitorInfo monitor, EdgeOptions o)
    {
        // The corner beside the taskbar belongs to Windows, and the toolbar does not reach it.
        if (p.Y < monitor.WorkArea.Y || p.Y >= monitor.WorkArea.Bottom)
            return false;
        var position = (p.Y - monitor.Bounds.Y) / (double)monitor.Bounds.Height;
        return position >= o.ZoneStart && position <= o.ZoneEnd;
    }
}

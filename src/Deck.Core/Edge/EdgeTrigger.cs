namespace Deck.Core.Edge;

/// <summary>Decides when a pointer resting on a monitor's edge should open the toolbar.</summary>
public sealed class EdgeTrigger
{
    private const int BandPixels = 2;
    private const int MaxVerticalDrift = 8;

    private string? monitorId;
    private int anchorY;
    private TimeSpan? restingSince;
    private bool fired;

    /// <summary>Returns a monitor id once per rest, or null. Pass only monitors where the trigger is allowed.</summary>
    public string? Update(PixelPoint p, bool buttonDown, TimeSpan now, IReadOnlyList<MonitorInfo> monitors, EdgeOptions o)
    {
        var monitor = monitors.FirstOrDefault(m => m.Bounds.Contains(p));
        if (monitor is null || !InBand(p, monitor.Bounds, o.Side))
        {
            monitorId = null;
            fired = false;
            return null;
        }

        if (monitor.Id != monitorId)
        {
            fired = false;
            Restart(monitor.Id, p, now);
        }

        if (fired)
            return null;

        if (buttonDown || !InZone(p, monitor.Bounds, o))
        {
            restingSince = null;
            return null;
        }

        if (restingSince is null || Math.Abs(p.Y - anchorY) > MaxVerticalDrift)
            Restart(monitor.Id, p, now);

        if (now - restingSince < o.Dwell)
            return null;

        fired = true;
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

    private static bool InZone(PixelPoint p, PixelRect b, EdgeOptions o)
    {
        var position = (p.Y - b.Y) / (double)b.Height;
        return position >= o.ZoneStart && position <= o.ZoneEnd;
    }
}

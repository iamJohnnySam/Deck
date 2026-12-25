using Deck.App.Platform;
using Deck.Core.Edge;
using Deck.Core.Settings;

namespace Deck.App.Toolbar;

public interface IToolbarSurface
{
    void Show(MonitorInfo monitor, Side side, bool takeFocus);
    /// <summary>Fits an open toolbar to its monitor after a display change.</summary>
    void Refit(MonitorInfo monitor);
    void Hide();

    /// <summary>Whether a point is on the open toolbar.</summary>
    bool Contains(PixelPoint point);

    /// <summary>True while the user is editing a field.</summary>
    bool HasActiveInput { get; }
}

/// <summary>Decides when the one toolbar opens, moves between monitors and closes.</summary>
public sealed class ToolbarController(
    IMonitorService monitors,
    IPointerService pointer,
    IFullScreenDetector fullScreen,
    IToolbarSurface surface,
    LiveSettings<MachineSettings> settings)
{
    private readonly EdgeTrigger trigger = new();
    private readonly AutoClose autoClose = new(TimeSpan.Zero);
    private MonitorInfo? openOn;
    private bool openedByKeyboard;

    public bool KeepOpen { get; set; }
    public bool MenuOpen { get; set; }
    public bool TriggerPaused { get; set; }
    public bool IsOpen => openOn is not null;

    private bool Hold => KeepOpen || MenuOpen || surface.HasActiveInput;

    /// <summary>Called every few milliseconds with a steadily increasing time.</summary>
    public void Tick(TimeSpan now)
    {
        var position = pointer.Position;
        var requested = trigger.Update(position, pointer.AnyButtonDown, now, AllowedMonitors(position), EdgeOptions());

        if (openOn is not null)
        {
            var latest = monitors.Current.FirstOrDefault(m => m.Id == openOn.Id);
            if (latest is null)
                Close();
            else if (latest != openOn)
                surface.Refit(openOn = latest);
        }

        if (requested is not null && requested != openOn?.Id && !MenuOpen && !surface.HasActiveInput)
        {
            Open(monitors.Current.First(m => m.Id == requested), byKeyboard: false, now);
            return;
        }

        autoClose.Delay = TimeSpan.FromMilliseconds(settings.Current.CloseDelayMs);
        if (IsOpen && autoClose.Update(surface.Contains(position), Hold, now))
            Close();
    }

    public void Toggle(TimeSpan now)
    {
        if (IsOpen)
        {
            Close();
            return;
        }

        var position = pointer.Position;
        var monitor = monitors.Current.FirstOrDefault(m => m.Bounds.Contains(position))
            ?? monitors.Current.FirstOrDefault(m => m.IsPrimary)
            ?? monitors.Current.FirstOrDefault();
        if (monitor is not null)
            Open(monitor, byKeyboard: true, now);
    }

    public void Close()
    {
        if (!IsOpen)
            return;
        openOn = null;
        surface.Hide();
    }

    /// <summary>Another window became active. A toolbar opened by shortcut has no pointer to close it, so it closes now.</summary>
    public void FocusLost()
    {
        if (openedByKeyboard && !Hold)
            Close();
    }

    private void Open(MonitorInfo monitor, bool byKeyboard, TimeSpan now)
    {
        openOn = monitor;
        openedByKeyboard = byKeyboard;
        autoClose.Opened(byKeyboard, now);
        surface.Show(monitor, settings.Current.Side, takeFocus: byKeyboard);
    }

    private IReadOnlyList<MonitorInfo> AllowedMonitors(PixelPoint position)
    {
        if (TriggerPaused)
            return [];
        var monitor = monitors.Current.FirstOrDefault(m => m.Bounds.Contains(position));
        return monitor is null || settings.Current.DisabledMonitors.Contains(monitor.Id) || fullScreen.IsFullScreen(monitor)
            ? [] : [monitor];
    }

    private EdgeOptions EdgeOptions()
    {
        var s = settings.Current;
        return new(s.Side, TimeSpan.FromMilliseconds(s.DwellMs), Math.Min(s.ZoneStart, s.ZoneEnd), Math.Max(s.ZoneStart, s.ZoneEnd));
    }
}

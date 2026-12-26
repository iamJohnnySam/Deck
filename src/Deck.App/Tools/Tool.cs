using CommunityToolkit.Mvvm.ComponentModel;
using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.Edge;

namespace Deck.App.Tools;

/// <summary>A second button on a tool's panel, beside Start.</summary>
public sealed record ToolAction(string Label, Action Run);

public sealed record ToolServices(IMouse Mouse, IMonitorService Monitors, StopSwitch Switch, TimeProvider Clock, Func<AppDescriptor, AppSettings> Settings, Func<ITicker> NewTicker);

/// <summary>
/// A tool that sends mouse input by itself until it is stopped. Everything runs on Deck's own thread,
/// so nothing can be sent after a stop, and nothing is sent while Deck is not responding.
/// </summary>
public abstract partial class Tool : ObservableObject, IDeckApp, IRunningApp
{
    private readonly ToolServices services;
    private readonly ITicker ticker;

    protected Tool(AppDescriptor descriptor, ToolServices services)
    {
        (Descriptor, this.services, ticker, Settings) = (descriptor, services, services.NewTicker(), services.Settings(descriptor));
        services.Switch.Changed += () => OnPropertyChanged(nameof(StopShortcut));
        Settings.Changed += key =>
        {
            if (key == "mark")
                OnPropertyChanged(nameof(ShowsMark));
        };
    }

    public AppDescriptor Descriptor { get; }

    /// <summary>The settings its panel shows. The rest are in its settings window.</summary>
    public abstract IReadOnlyList<string> MainSettings { get; }
    public abstract string StartText { get; }
    public abstract bool ReadsSettingsWhileRunning { get; }

    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>What it is doing, or why it is not.</summary>
    [ObservableProperty]
    public partial string Status { get; protected set; } = "";

    /// <summary>A second button for its panel, or null for none.</summary>
    public virtual ToolAction? SecondAction => null;

    /// <summary>True when it should start as Deck starts.</summary>
    public virtual bool StartsWithDeck => false;

    public string StopShortcut => services.Switch.Shortcut;
    public bool ShowsMark => Settings.Get<bool>("mark");

    protected AppSettings Settings { get; }
    protected IMouse Mouse => services.Mouse;
    protected TimeSpan Now => services.Clock.GetElapsedTime(0);
    protected DateTime LocalTime => services.Clock.GetLocalNow().DateTime;

    /// <summary>Returns a message for the user when it could not start.</summary>
    public string? Start()
    {
        if (IsRunning)
            return null;
        ticker.Stop();
        if ((Prepare() ?? services.Switch.Arm(this)) is { } problem)
            return Status = problem;
        OnPropertyChanged(nameof(StopShortcut));
        IsRunning = true;
        Begin();
        return null;
    }

    public virtual void Stop(string why = "Stopped.")
    {
        ticker.Stop();
        if (!IsRunning)
            return;
        services.Switch.Release(this);
        Status = why;
        IsRunning = false;
    }

    /// <summary>Windows was locked, or the PC is going to sleep.</summary>
    public virtual void Locked() => Stop("Stopped because Windows was locked.");

    public virtual void Unlocked()
    {
    }

    public object CreatePanel(AppSettings settings) => new ToolPanel(new ToolPanelViewModel(this, settings));

    public void Invoke(string actionId)
    {
        if (actionId == "stop")
            Stop();
        else if (Start() is { } problem)
            throw new InvalidOperationException(problem);
    }

    /// <summary>Reads the settings. Returns a message for the user when it cannot start with them.</summary>
    protected abstract string? Prepare();

    /// <summary>Starts the timer.</summary>
    protected abstract void Begin();

    protected void Every(TimeSpan period, Action tick) => ticker.Start(period, () =>
    {
        try
        {
            tick();
        }
        catch (Exception problem)
        {
            // Better to stop than to carry on in an unknown state.
            Stop($"Stopped after a problem: {problem.Message}");
        }
    });

    protected void StopTicking() => ticker.Stop();

    protected MonitorInfo? MonitorAt(PixelPoint point) => services.Monitors.Current.FirstOrDefault(m => m.Bounds.Contains(point));

    protected static string InWords(TimeSpan time) => time.TotalSeconds switch
    {
        <= 1 => "1 second",
        < 120 => $"{Math.Ceiling(time.TotalSeconds):0} seconds",
        _ => $"{Math.Ceiling(time.TotalMinutes):0} minutes",
    };
}

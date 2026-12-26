using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.App.Pill;
using Deck.Core.Apps;
using Deck.Core.Pill;
using Deck.Core.Tools;

namespace Deck.App.Timer;

/// <summary>Counts down, and says so when the time is up. A timer does not outlive Deck.</summary>
public sealed partial class TimerApp : ObservableObject, IDeckApp, IRunningApp, IPillSource
{
    private static readonly IReadOnlyList<PillButton> Running = [new("toggle", "Pause", "\uE769"), new("reset", "Stop", "\uE71A")];
    private static readonly IReadOnlyList<PillButton> Paused = [new("toggle", "Go on", "\uE768"), new("reset", "Stop", "\uE71A")];
    private static readonly IReadOnlyList<PillButton> Finished = [new("reset", "Dismiss"), new("more", "5 more minutes")];
    private static readonly TimeSpan More = TimeSpan.FromMinutes(5);

    private readonly Countdown countdown = new();
    private readonly TimeProvider clock;
    private readonly AppSettings settings;
    private readonly Action ring;

    /// <param name="ring">Makes the sound at the end.</param>
    public TimerApp(TimeProvider clock, Func<AppDescriptor, AppSettings> settings, Action ring)
    {
        (this.clock, this.settings, this.ring) = (clock, settings(Description), ring);
        Minutes = this.settings.Get<double>("minutes").ToString(CultureInfo.CurrentCulture);
        this.settings.Changed += _ => OnPropertyChanged(nameof(Presets));
    }

    public static AppDescriptor Description { get; } = new("countdown", "Timer", AppKind.BuiltIn, "\uE916",
        [new("start", "Start"), new("toggle", "Pause or go on"), new("reset", "Stop")],
        [
            new("minutes", "Usual length (minutes)", SettingType.Number, SettingDefinition.Json(10), 0.1, 1440),
            new("presets", "Lengths to choose from (minutes)", SettingType.Text, SettingDefinition.Json("5, 10, 25, 45")),
            new("sound", "Make a sound at the end", SettingType.Toggle, SettingDefinition.Json(true)),
        ]);

    public AppDescriptor Descriptor => Description;

    /// <summary>Raised once when the time is up.</summary>
    public event Action? TimeIsUp;

    public CountdownState State => countdown.State;
    public bool IsRunning => State == CountdownState.Running;
    public bool IsReady => State == CountdownState.Ready;
    public bool IsCounting => State is CountdownState.Running or CountdownState.Paused;
    public string ToggleText => State == CountdownState.Paused ? "Go on" : "Pause";
    public string StopText => State == CountdownState.Finished ? "Dismiss" : "Stop";

    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    /// <summary>What is typed as the length.</summary>
    [ObservableProperty]
    public partial string Minutes { get; set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    public IReadOnlyList<double> Presets => [.. settings.Get<string>("presets").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
        .Select(part => TryRead(part, out var minutes) ? minutes : 0).Where(m => m > 0).Distinct().Take(8)];

    private TimeSpan Now => clock.GetElapsedTime(0);

    public object CreatePanel(AppSettings settings) => new TimerPanel { DataContext = this };

    public void Invoke(string actionId)
    {
        switch (actionId)
        {
            case "start": StartFor(settings.Get<double>("minutes")); break;
            case "toggle": Toggle(); break;
            case "reset": Reset(); break;
        }
    }

    /// <summary>Call several times a second.</summary>
    public void Tick()
    {
        if (countdown.Update(Now))
        {
            Refresh();
            if (settings.Get<bool>("sound"))
                ring();
            TimeIsUp?.Invoke();
        }
        else if (IsRunning)
        {
            Text = Countdown.Show(countdown.Left(Now));
        }
    }

    public IEnumerable<PillCard> Cards(TimeSpan now)
    {
        if (IsReady)
            return [];
        if (State == CountdownState.Finished)
            return [new("countdown", "\uEA8F", "Time is up", PillUrgency.Insisting) { Detail = $"{InWords(countdown.Length)} timer", Buttons = Finished }];
        return [new("countdown", Description.Icon, Text, PillUrgency.Steady)
        {
            Detail = State == CountdownState.Paused ? "Paused" : null, Buttons = IsRunning ? Running : Paused,
            Level = countdown.Left(Now) / countdown.Length,
        }];
    }

    public void Press(string card, string button)
    {
        if (button == "more")
        {
            countdown.Add(More, Now);
            Refresh();
        }
        else
        {
            Invoke(button);
        }
    }

    [RelayCommand]
    private void Start()
    {
        if (TryRead(Minutes, out var minutes))
            StartFor(minutes);
        else
            Error = "Enter a number of minutes, up to 1440.";
    }

    [RelayCommand]
    public void StartFor(double minutes)
    {
        Error = null;
        countdown.Start(TimeSpan.FromMinutes(minutes), Now);
        Refresh();
    }

    [RelayCommand]
    private void Toggle()
    {
        if (IsRunning)
            countdown.Pause(Now);
        else
            countdown.Resume(Now);
        Refresh();
    }

    [RelayCommand]
    public void Reset()
    {
        countdown.Reset();
        Refresh();
    }

    private void Refresh()
    {
        Text = State == CountdownState.Finished ? "Time is up" : Countdown.Show(countdown.Left(Now));
        foreach (var name in new[] { nameof(State), nameof(IsRunning), nameof(IsReady), nameof(IsCounting), nameof(ToggleText), nameof(StopText) })
            OnPropertyChanged(name);
    }

    private static bool TryRead(string text, out double minutes) =>
        (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out minutes)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out minutes))
        && minutes is >= 0.1 and <= 1440;

    private static string InWords(TimeSpan time) => time.TotalMinutes == 1 ? "1 minute" : $"{time.TotalMinutes:0.##} minute";
}

using System.Windows;
using Deck.App.Pill;
using Deck.App.Platform;
using Deck.App.Themes;
using Deck.App.Timer;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Pill;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;
using Deck.Core.Tools;

namespace Deck.App.Tests;

public sealed class PillControllerTests : IDisposable
{
    private sealed class Screens : IMonitorService
    {
        public IReadOnlyList<MonitorInfo> Current { get; set; } = [new("side", new(-1920, 0, 1920, 1080), new(-1920, 0, 1920, 1080), 1, false), new("main", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1, true)];
        public event Action? Changed { add { } remove { } }
    }

    private sealed class Pointer : IPointerService
    {
        public PixelPoint Position { get; set; }
        public bool AnyButtonDown => false;
    }

    private sealed class FullScreen : IFullScreenDetector
    {
        public bool IsOn { get; set; }
        public int Asked { get; private set; }
        public bool IsFullScreen(MonitorInfo monitor) { Asked++; return IsOn; }
    }

    private sealed class Surface : IPillSurface
    {
        public List<string> Shown { get; } = [];
        public bool IsOver { get; set; }
        public bool Contains(PixelPoint point) => IsOver;
        public void Show(PillView view, MonitorInfo monitor, bool isAtBottom) =>
            Shown.Add($"{view.Shape} {string.Join('+', view.Cards.Select(c => c.Title))} {monitor.Id} {(isAtBottom ? "bottom" : "top")}");
        public event Action<string, string>? Pressed;
        public void Press(string card, string button) => Pressed!(card, button);
    }

    private sealed class Source(string id) : IPillSource
    {
        public string? Title { get; set; }
        public List<string> Pressed { get; } = [];
        public IEnumerable<PillCard> Cards(TimeSpan now) => Title is null ? [] : [new(id, "g", Title, PillUrgency.Steady)];
        public void Press(string card, string button) => Pressed.Add($"{card}:{button}");
    }

    private readonly TempFolder folder = new();
    private readonly LiveSettings<AppearanceSettings> appearance;
    private readonly LiveSettings<MachineSettings> machine;
    private readonly FullScreen fullScreen = new();
    private readonly Surface surface = new();
    private readonly Source first = new("first"), second = new("second");
    private readonly PillController pill;
    private int now;

    public PillControllerTests()
    {
        var store = new JsonFileStore(folder.Path, new ManualClock());
        (appearance, machine) = (new(store, "appearance.json"), new(store, "machine.json"));
        pill = new([first, second], surface, new Screens(), new Pointer(), fullScreen, appearance, machine);
    }

    public void Dispose() => folder.Dispose();

    private string? Run(int ms = 300)
    {
        surface.Shown.Clear();
        for (var end = now + ms; now < end; now += 30)
            pill.Tick(TimeSpan.FromMilliseconds(now));
        return surface.Shown.LastOrDefault();
    }

    [Fact]
    public void Shows_what_there_is_on_the_main_monitor_and_only_when_it_changes()
    {
        Run();
        first.Title = "One";
        Assert.Equal("Small One main top", Run());
        Assert.Null(Run());
        second.Title = "Two";
        Assert.Equal("Small One+Two main top", Run());
        (first.Title, second.Title) = (null, null);
        Assert.Equal("Away  main top", Run());
    }

    [Fact]
    public void News_that_asks_for_it_shows_at_once()
    {
        Run();
        first.Title = "One";
        pill.Refresh();
        Assert.Equal("Small One main top", Run(30));
    }

    [Fact]
    public void A_button_goes_to_the_card_it_is_on()
    {
        (first.Title, second.Title) = ("One", "Two");
        Run();
        surface.Press("second", "stop");
        surface.Press("gone", "stop");
        Assert.Equal(["second:stop"], second.Pressed);
        Assert.Empty(first.Pressed);
    }

    [Fact]
    public void Turned_off_it_shows_nothing()
    {
        first.Title = "One";
        Run();
        appearance.Update(a => a with { Pill = false });
        Assert.Equal("Away  main top", Run());
        appearance.Update(a => a with { Pill = true });
        Assert.Equal("Small One main top", Run());
    }

    [Theory]
    [InlineData(false, Side.Right, "top")]
    [InlineData(true, Side.Right, "bottom")]
    [InlineData(false, Side.Top, "bottom")]
    [InlineData(true, Side.Bottom, "top")]
    public void Keeps_off_the_edge_the_bar_is_on(bool isAtBottom, Side bar, string expected)
    {
        machine.Update(m => m with { Side = bar });
        appearance.Update(a => a with { PillAtBottom = isAtBottom });
        first.Title = "One";
        Assert.Equal($"Small One main {expected}", Run());
    }

    [Fact]
    public void Looks_for_full_screen_windows_only_when_there_is_something_to_show()
    {
        Run(2000);
        Assert.Equal(0, fullScreen.Asked);
        (first.Title, fullScreen.IsOn) = ("One", true);
        Run();
        Assert.DoesNotContain(surface.Shown, s => s.Contains("One"));
    }
}

public sealed class PillSourceTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private sealed class Player : IMusic
    {
        public Track? Current { get; set; }
        public List<string> Sent { get; } = [];
        public void Previous() => Sent.Add("previous");
        public void Toggle() => Sent.Add("toggle");
        public void Next() => Sent.Add("next");
    }

    private sealed class Speakers : IVolume
    {
        public event Action<double, bool>? Changed;
        public void Set(double level, bool isMuted = false) => Changed!(level, isMuted);
    }

    [Fact]
    public void Music_shows_while_it_plays_and_for_a_while_after_a_pause()
    {
        var (player, isOn) = (new Player { Current = new("Song", "Singer", false) }, true);
        var cards = new MusicCards(player, () => isOn);
        Assert.Empty(cards.Cards(S(0)));

        player.Current = new("Song", "Singer", true);
        var card = Assert.Single(cards.Cards(S(1)));
        Assert.Equal(("Song", "Singer", PillUrgency.Quiet, "Pause"), (card.Title, card.Detail, card.Urgency, card.Buttons[1].Label));
        Assert.Equal(card, Assert.Single(cards.Cards(S(2))));

        player.Current = new("Song", "", false);
        card = Assert.Single(cards.Cards(S(31)));
        Assert.Equal((null, "Play"), (card.Detail, card.Buttons[1].Label));
        Assert.Empty(cards.Cards(S(32)));

        player.Current = new("Song", null, true);
        isOn = false;
        Assert.Empty(cards.Cards(S(33)));
        isOn = true;
        player.Current = new("", null, true);
        Assert.Empty(cards.Cards(S(34)));
        foreach (var button in card.Buttons)
            cards.Press("music", button.Id);
        Assert.Equal(["previous", "toggle", "next"], player.Sent);
    }

    [Fact]
    public void Volume_shows_for_a_moment_after_each_change()
    {
        var speakers = new Speakers();
        var cards = new VolumeCards(speakers, () => true);
        Assert.Empty(cards.Cards(S(0)));
        speakers.Set(0.42);
        Assert.Equal(("42%", 0.42), (Assert.Single(cards.Cards(S(10))).Title, cards.Cards(S(10)).Single().Level));
        speakers.Set(0.5, true);
        Assert.Equal(("Muted", 0.0), (cards.Cards(S(11.5)).Single().Title, cards.Cards(S(11.5)).Single().Level));
        Assert.Single(cards.Cards(S(13)));
        Assert.Empty(cards.Cards(S(13.2)));
        Assert.Empty(cards.Cards(S(14)));
    }
}

public sealed class TimerAppTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly ManualClock clock = new();
    private readonly AppSettingsRegistry registry;
    private readonly TimerApp timer;
    private int rings;
    private int ends;

    public TimerAppTests()
    {
        var store = new JsonFileStore(folder.Path, clock);
        registry = new(store, store);
        timer = new(clock, registry.For, () => rings++);
        timer.TimeIsUp += () => ends++;
    }

    public void Dispose() => folder.Dispose();

    private PillCard? After(double seconds)
    {
        clock.Now += TimeSpan.FromSeconds(seconds);
        timer.Tick();
        return timer.Cards(default).SingleOrDefault();
    }

    [Fact]
    public void Counts_down_rings_once_and_waits_for_an_answer()
    {
        Assert.Null(After(0));
        timer.Minutes = "2";
        timer.StartCommand.Execute(null);
        Assert.True(timer.IsRunning);
        var card = After(30)!;
        Assert.Equal(("1:30", 0.75, PillUrgency.Steady), (card.Title, card.Level, card.Urgency));
        card = After(90)!;
        After(5);
        Assert.Equal((PillUrgency.Insisting, "2 minute timer", 1, 1), (card.Urgency, card.Detail, rings, ends));
        Assert.False(timer.IsRunning);

        timer.Press("countdown", "more");
        Assert.Equal("5:00", After(0)!.Title);
        timer.Press("countdown", "reset");
        Assert.Null(After(0));
    }

    [Fact]
    public void Pause_holds_the_time_and_is_said()
    {
        timer.Invoke("start");
        After(60);
        timer.Press("countdown", "toggle");
        var card = After(600)!;
        Assert.Equal(("9:00", "Paused", "Go on"), (card.Title, card.Detail, timer.ToggleText));
        timer.Invoke("toggle");
        Assert.Equal("8:59", After(1)!.Title);
    }

    [Fact]
    public void Sound_can_be_turned_off()
    {
        registry.For(TimerApp.Description).TrySet("sound", SettingDefinition.Json(false), out _);
        timer.StartFor(1);
        After(61);
        Assert.Equal((0, 1), (rings, ends));
    }

    [Theory]
    [InlineData("ten")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("9999")]
    [InlineData("NaN")]
    public void A_length_that_makes_no_sense_is_refused_with_a_reason(string typed)
    {
        timer.Minutes = typed;
        timer.StartCommand.Execute(null);
        Assert.True(timer.IsReady);
        Assert.NotNull(timer.Error);
    }

    [Fact]
    public void Presets_skip_what_is_not_a_length()
    {
        registry.For(TimerApp.Description).TrySet("presets", SettingDefinition.Json("3; x, 3 20,0"), out _);
        Assert.Equal([3, 20], timer.Presets);
    }
}

/// <summary>The real pill, beyond the edge of any screen.</summary>
[Collection(TestApplication.Collection)]
public sealed class PillWindowTests
{
    private static readonly MonitorInfo Away = new("away", new(-9000, -9000, 1920, 1080), new(-9000, -9000, 1920, 1040), 1, true);
    private static readonly PillButton[] Buttons = [new("stop", "Stop", "\uE71A"), new("more", "More")];
    private static readonly PillCard Tool = new("tool", "\uE962", "Auto clicker", PillUrgency.Steady) { Detail = "Ctrl+Alt+S stops it", Buttons = Buttons };
    private static readonly PillCard Music = new("music", "\uEC4F", "A song", PillUrgency.Quiet);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Grows_shrinks_tucks_and_leaves(bool isAtBottom) => TestApplication.Run(application =>
    {
        using var folder = new TempFolder();
        var appearance = new LiveSettings<AppearanceSettings>(new JsonFileStore(folder.Path, new ManualClock()), "appearance.json");
        using var theme = new ThemeService(application, appearance);
        Mover.Choice = new(default, default, true);
        var window = new PillWindow(appearance);
        IPillSurface pill = window;
        Assert.False(window.IsVisible);

        pill.Show(new(PillShape.Small, [Tool, Music]), Away, isAtBottom);
        Assert.True(window.IsVisible);
        var small = window.Outline;
        Assert.InRange(small.Width, 150, 400);
        Assert.Equal(34, small.Height);
        Assert.Equal(210, small.X + small.Width / 2, 1);
        Assert.Equal(isAtBottom ? 492 : 8, isAtBottom ? small.Bottom : small.Y, 1);

        // Its middle, the screen edge beside it, and a place well clear of it.
        var middle = -9000 + 960;
        var edge = isAtBottom ? -9000 + 1039 : -9000;
        Assert.True(pill.Contains(new(middle, edge)));
        Assert.True(pill.Contains(new(middle, isAtBottom ? edge - 20 : edge + 20)));
        Assert.False(pill.Contains(new(middle + 205, edge)));
        Assert.False(pill.Contains(new(middle, isAtBottom ? edge - 80 : edge + 80)));

        pill.Show(new(PillShape.Open, [Tool, Music]), Away, isAtBottom);
        Assert.Equal(352, window.Outline.Width);
        Assert.InRange(window.Outline.Height, 110, 260);

        pill.Show(new(PillShape.Tucked, [Music]), Away, isAtBottom);
        Assert.InRange(window.Outline.Height, 3, 8);

        pill.Show(PillView.Nothing, Away, isAtBottom);
        Assert.False(pill.Contains(new(middle, edge)));
        Assert.True(TestApplication.WaitUntil(() => !window.IsVisible));

        pill.Show(new(PillShape.Small, [Music]), Away, isAtBottom);
        Assert.True(window.IsVisible);
        Assert.True(window.Outline.Width < small.Width);
        pill.Show(PillView.Nothing, Away, isAtBottom);
        TestApplication.WaitUntil(() => !window.IsVisible);
    });
}

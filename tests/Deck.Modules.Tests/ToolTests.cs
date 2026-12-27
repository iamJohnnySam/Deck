using System.Text.Json;
using Deck.App.Platform;
using Deck.App.Tools;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;
using Deck.Core.Tools;
using Deck.App.Tests;

namespace Deck.Modules.Tests;

public sealed class FakeMouse(ManualClock clock) : IMouse
{
    private DateTimeOffset lastInput = clock.Now;

    public List<string> Sent { get; } = [];
    public PixelPoint Position { get; set; } = new(500, 500);
    public bool AnyButtonDown { get; set; }
    public bool AnyKeyDown { get; set; }
    public bool OnBattery { get; set; }
    public bool Refuses { get; set; }
    public bool IgnoresMoves { get; set; }
    public ClickTarget Target { get; set; }
    public TimeSpan IdleFor => clock.Now - lastInput;

    public void UserActs() => lastInput = clock.Now;
    public ClickTarget TargetAt(PixelPoint point) => Target;

    public bool Click(MouseButton button, bool twice, PixelPoint? at)
    {
        if (!Send($"{button}{(twice ? " twice" : "")}{(at is { } p ? $" at {p.X},{p.Y}" : "")}"))
            return false;
        // As in Windows, a click at a point leaves the pointer there.
        Position = at ?? Position;
        return true;
    }

    public bool Nudge() => Send("nudge");
    public bool Scroll() => Send("scroll");

    public bool MoveTo(PixelPoint point)
    {
        if (!Send("move"))
            return false;
        if (!IgnoresMoves)
            Position = point;
        return true;
    }

    private bool Send(string what)
    {
        if (Refuses)
            return false;
        Sent.Add(what);
        lastInput = clock.Now;
        return true;
    }
}

public sealed class FakeTicker : ITicker
{
    public TimeSpan Period { get; private set; }
    public Action? Tick { get; private set; }
    public void Start(TimeSpan period, Action tick) => (Period, Tick) = (period, tick);
    public void Stop() => Tick = null;
}

public sealed class ToolTests : IDisposable
{
    private sealed class Screens : IMonitorService
    {
        public IReadOnlyList<MonitorInfo> Current { get; set; } = [new("A", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1, true)];
        public event Action? Changed { add { } remove { } }
    }

    private readonly TempFolder folder = new();
    private readonly ManualClock clock = new();
    private readonly FakeMouse mouse;
    private readonly FakeHotkeys hotkeys = new();
    private readonly List<FakeTicker> tickers = [];
    private readonly Screens screens = new();
    private readonly LiveSettings<MachineSettings> machine;
    private readonly AppSettingsRegistry registry;
    private readonly StopSwitch stop;
    private readonly AutoClicker.AutoClicker clicker;
    private readonly MouseMover.MouseMover mover;

    public ToolTests()
    {
        mouse = new(clock);
        var store = new JsonFileStore(folder.Path, clock);
        machine = new(store, "machine.json");
        registry = new(store, new JsonFileStore(folder["local"], clock));
        stop = new(hotkeys, machine);
        var services = new ToolServices(mouse, screens, stop, clock, registry.For, () => { tickers.Add(new()); return tickers[^1]; });
        clicker = new(ModuleDescriptor.Of("auto-clicker"), services);
        mover = new(ModuleDescriptor.Of("mouse-mover"), services);
    }

    public void Dispose() => folder.Dispose();


    private void Set<T>(Tool tool, string key, T value) => Assert.True(registry.For(tool.Descriptor).TrySet(key, SettingDefinition.Json(value), out var error), error);

    private void Pass(double seconds)
    {
        for (var end = clock.Now.AddSeconds(seconds); clock.Now < end;)
        {
            clock.Now = clock.Now.AddMilliseconds(5);
            foreach (var ticker in tickers)
                ticker.Tick?.Invoke();
        }
    }

    [Fact]
    public void Clicking_starts_after_the_countdown_and_follows_the_settings()
    {
        Set(clicker, "button", "Right");
        Set(clicker, "clicks", "Twice");
        Assert.Null(clicker.Start());
        Assert.True(clicker.IsRunning);
        Pass(2.9);
        Assert.Empty(mouse.Sent);
        Pass(1.1);
        Assert.InRange(mouse.Sent.Count, 10, 12);
        Assert.All(mouse.Sent, s => Assert.Equal("Right twice", s));
    }

    [Fact]
    public void Ten_milliseconds_is_kept_up()
    {
        Set(clicker, "every", 10);
        clicker.Start();
        Pass(4);
        Assert.InRange(mouse.Sent.Count, 98, 102);
    }

    [Fact]
    public void The_shortcut_stops_everything_at_once_and_is_then_given_back()
    {
        clicker.Start();
        mover.Start();
        Pass(4);
        var tick = tickers[0].Tick!;
        hotkeys.Registered.Single(r => r.Value.Keys == "Ctrl+Alt+S").Value.Action();
        var sent = mouse.Sent.Count;
        tick();
        Pass(200);
        Assert.Equal(sent, mouse.Sent.Count);
        Assert.False(clicker.IsRunning);
        Assert.False(mover.IsRunning);
        Assert.Empty(hotkeys.Registered);
    }

    [Fact]
    public void The_shortcut_stays_while_another_tool_still_runs()
    {
        clicker.Start();
        mover.Start();
        clicker.Stop();
        Assert.Single(hotkeys.Registered);
    }

    [Fact]
    public void Nothing_starts_without_its_stop_shortcut()
    {
        hotkeys.TakenByOthers.Add("Ctrl+Alt+S");
        Assert.Contains("Ctrl+Alt+S", clicker.Start());
        Assert.Contains("Ctrl+Alt+S", mover.Start());
        Assert.Contains("Ctrl+Alt+S", clicker.Status);
        Pass(200);
        Assert.False(clicker.IsRunning);
        Assert.Empty(mouse.Sent);
        Assert.Null(stop.Change("Ctrl+Alt+Q"));
        Assert.Null(clicker.Start());
    }

    [Fact]
    public void An_unreadable_saved_shortcut_also_blocks_the_start()
    {
        machine.Update(m => m with { StopShortcut = "S" });
        Assert.NotNull(clicker.Start());
        Assert.False(clicker.IsRunning);
    }

    [Fact]
    public void The_shortcut_can_change_while_a_tool_runs_but_not_to_a_taken_one()
    {
        hotkeys.TakenByOthers.Add("Ctrl+Alt+T");
        clicker.Start();
        Assert.NotNull(stop.Change("Ctrl+Alt+T"));
        Assert.Equal("Ctrl+Alt+S", hotkeys.Registered.Single().Value.Keys);
        Assert.Null(stop.Change("Ctrl+Alt+Q"));
        Assert.Equal("Ctrl+Alt+Q", machine.Current.StopShortcut);
        hotkeys.Registered.Single().Value.Action();
        Assert.False(clicker.IsRunning);
        Assert.Null(stop.Change("Ctrl+Alt+W"));
        Assert.Empty(hotkeys.Registered);
    }

    [Theory]
    [InlineData(ClickTarget.Deck)]
    [InlineData(ClickTarget.Protected)]
    public void Deck_and_administrator_programs_are_never_clicked(ClickTarget target)
    {
        mouse.Target = target;
        clicker.Start();
        Pass(4);
        Assert.Empty(mouse.Sent);
        Assert.True(clicker.IsRunning);
        Assert.Contains(target == ClickTarget.Deck ? "over Deck" : "administrator", clicker.Status);
        mouse.Target = ClickTarget.Normal;
        Pass(1);
        Assert.InRange(mouse.Sent.Count, 9, 12);
    }

    [Fact]
    public void Clicking_waits_while_the_user_holds_a_button()
    {
        mouse.AnyButtonDown = true;
        clicker.Start();
        Pass(4);
        Assert.Empty(mouse.Sent);
    }

    /// <summary>The pointer moves 5 pixels every 50 ms.</summary>
    private void PassMoving(double seconds)
    {
        for (var i = 0; i < seconds * 20; i++)
        {
            mouse.Position = new(mouse.Position.X + (i % 40 < 20 ? 5 : -5), mouse.Position.Y);
            Pass(0.05);
        }
    }

    [Fact]
    public void Moving_the_mouse_does_not_pause_clicking_unless_asked()
    {
        clicker.Start();
        Pass(3);
        PassMoving(1);
        Assert.InRange(mouse.Sent.Count, 9, 12);
    }

    [Fact]
    public void Clicking_pauses_while_the_mouse_moves_and_carries_on_once_it_is_still()
    {
        Set(clicker, "pauseOnMove", true);
        clicker.Start();
        Pass(4);
        var before = mouse.Sent.Count;
        Assert.InRange(before, 9, 12);

        PassMoving(2);
        Assert.InRange(mouse.Sent.Count, before, before + 1);
        Assert.True(clicker.IsRunning);
        Assert.Contains("Paused", clicker.Status);

        before = mouse.Sent.Count;
        Pass(0.8);
        Assert.Equal(before, mouse.Sent.Count);
        Pass(1.3);
        Assert.InRange(mouse.Sent.Count, before + 8, before + 13);
        Assert.StartsWith("Clicking", clicker.Status);
    }

    [Fact]
    public void How_long_the_mouse_must_be_still_can_be_set()
    {
        Set(clicker, "pauseOnMove", true);
        Set(clicker, "still", 5);
        clicker.Start();
        PassMoving(4);
        Pass(4.8);
        Assert.Empty(mouse.Sent);
        Pass(1);
        Assert.NotEmpty(mouse.Sent);
    }

    [Fact]
    public void A_pause_uses_up_none_of_the_set_number()
    {
        Set(clicker, "pauseOnMove", true);
        Set(clicker, "count", 5);
        clicker.Start();
        PassMoving(6);
        Assert.Empty(mouse.Sent);
        Pass(3);
        Assert.Equal(5, mouse.Sent.Count);
    }

    [Fact]
    public void A_tremble_of_the_mouse_does_not_pause_clicking()
    {
        Set(clicker, "pauseOnMove", true);
        clicker.Start();
        Pass(3);
        for (var i = 0; i < 20; i++)
        {
            mouse.Position = new(500 + (i % 2), 500);
            Pass(0.05);
        }

        Assert.InRange(mouse.Sent.Count, 9, 12);
    }

    [Fact]
    public void A_slow_movement_also_pauses_clicking()
    {
        Set(clicker, "pauseOnMove", true);
        clicker.Start();
        Pass(3.2);
        var before = mouse.Sent.Count;
        for (var i = 0; i < 40; i++)
        {
            mouse.Position = new(mouse.Position.X + 1, 500);
            Pass(0.05);
        }

        Assert.InRange(mouse.Sent.Count, before, before + 3);
    }

    [Fact]
    public void Going_to_the_fixed_point_is_not_the_user_moving_the_mouse()
    {
        Set(clicker, "pauseOnMove", true);
        Set(clicker, "place", "At a fixed point");
        Set(clicker, "point", "1000, 20");
        clicker.Start();
        Pass(4);
        Assert.InRange(mouse.Sent.Count, 9, 12);

        var before = mouse.Sent.Count;
        PassMoving(2);
        Assert.InRange(mouse.Sent.Count, before, before + 1);
        Pass(1.5);
        Assert.True(mouse.Sent.Count > before + 2);
        Assert.Equal(new(1000, 20), mouse.Position);
    }

    [Fact]
    public void Clicking_ends_by_itself_after_the_set_number()
    {
        Set(clicker, "count", 5);
        clicker.Start();
        Pass(10);
        Assert.Equal(5, mouse.Sent.Count);
        Assert.False(clicker.IsRunning);
        Assert.Contains("5", clicker.Status);
        Assert.Empty(hotkeys.Registered);
    }

    [Fact]
    public void Clicks_windows_refuses_are_not_counted()
    {
        mouse.Refuses = true;
        Set(clicker, "count", 5);
        clicker.Start();
        Pass(5);
        Assert.True(clicker.IsRunning);
        Assert.Contains("Windows", clicker.Status);
    }

    [Fact]
    public void A_fixed_point_must_be_chosen_and_must_be_on_a_screen()
    {
        Set(clicker, "place", "At a fixed point");
        Assert.NotNull(clicker.Start());
        Set(clicker, "point", "5000, 20");
        Assert.NotNull(clicker.Start());
        Set(clicker, "point", "1000, 20");
        Assert.Null(clicker.Start());
        Pass(3.1);
        Assert.Contains("Left at 1000,20", mouse.Sent);

        screens.Current = [new("B", new(0, 0, 800, 600), new(0, 0, 800, 600), 1, true)];
        var sent = mouse.Sent.Count;
        Pass(1);
        Assert.Equal(sent, mouse.Sent.Count);
        Assert.False(clicker.IsRunning);
    }

    [Fact]
    public void The_point_is_taken_from_the_pointer_after_the_countdown()
    {
        clicker.PickPoint();
        mouse.Position = new(12, 34);
        Pass(3.1);
        Assert.Equal("12, 34", registry.For(clicker.Descriptor).Get<string>("point"));
        Assert.Equal("At a fixed point", registry.For(clicker.Descriptor).Get<string>("place"));
        Assert.False(clicker.IsRunning);
        Assert.Empty(mouse.Sent);
    }

    [Fact]
    public void Starting_while_the_point_is_being_chosen_gives_up_choosing()
    {
        clicker.PickPoint();
        Assert.Null(clicker.Start());
        Pass(4);
        Assert.Equal("", registry.For(clicker.Descriptor).Get<string>("point"));
        Assert.NotEmpty(mouse.Sent);
    }

    [Fact]
    public void Locking_stops_both_and_only_the_mover_can_return()
    {
        Set(mover, "startAfterUnlock", true);
        clicker.Start();
        mover.Start();
        clicker.Locked();
        mover.Locked();
        Assert.False(clicker.IsRunning);
        Assert.False(mover.IsRunning);
        clicker.Unlocked();
        mover.Unlocked();
        Assert.False(clicker.IsRunning);
        Assert.True(mover.IsRunning);
        mover.Stop();
        mover.Locked();
        mover.Unlocked();
        Assert.False(mover.IsRunning);
    }

    [Fact]
    public void Unlocking_does_not_start_the_mover_unless_asked()
    {
        mover.Start();
        mover.Locked();
        mover.Unlocked();
        Assert.False(mover.IsRunning);
    }

    [Fact]
    public void The_menu_starts_and_stops_and_reports_a_refusal()
    {
        clicker.Invoke("start");
        Assert.True(clicker.IsRunning);
        clicker.Invoke("stop");
        Assert.False(clicker.IsRunning);
        hotkeys.TakenByOthers.Add("Ctrl+Alt+S");
        Assert.Throws<InvalidOperationException>(() => clicker.Invoke("start"));
    }

    [Fact]
    public void The_mover_moves_after_the_wait_and_puts_the_pointer_back()
    {
        mover.Start();
        Pass(59);
        Assert.Empty(mouse.Sent);
        Pass(2);
        Assert.NotEmpty(mouse.Sent);
        Assert.Equal(new(500, 500), mouse.Position);
        var first = mouse.Sent.Count;
        Pass(57);
        Assert.Equal(first, mouse.Sent.Count);
        Pass(4);
        Assert.Equal(2 * first, mouse.Sent.Count);
    }

    [Fact]
    public void Using_the_mouse_or_keyboard_restarts_the_wait()
    {
        mover.Start();
        Pass(50);
        mouse.UserActs();
        Pass(50);
        Assert.Empty(mouse.Sent);
        Pass(11);
        Assert.NotEmpty(mouse.Sent);
    }

    [Fact]
    public void The_mover_lets_go_when_the_user_takes_the_mouse()
    {
        Set(mover, "distance", 500);
        Set(mover, "speed", "Slow");
        mover.Start();
        Pass(61);
        Assert.NotEmpty(mouse.Sent);
        Assert.NotEqual(new(500, 500), mouse.Position);
        mouse.Position = new(900, 100);
        mouse.UserActs();
        var sent = mouse.Sent.Count;
        Pass(30);
        Assert.Equal(sent, mouse.Sent.Count);
        Assert.Equal(new(900, 100), mouse.Position);
    }

    [Fact]
    public void A_refused_move_is_explained_and_tried_again_later()
    {
        mouse.IgnoresMoves = true;
        mover.Start();
        Pass(62);
        Assert.InRange(mouse.Sent.Count, 1, 2);
        Assert.Contains("Windows", mover.Status);
        Assert.True(mover.IsRunning);
    }

    [Fact]
    public void Without_visible_movement_nothing_moves()
    {
        Set(mover, "movement", "Without visible movement");
        mover.Start();
        Pass(61);
        Assert.Equal(["nudge"], mouse.Sent);
    }

    [Theory]
    [InlineData("Click", "Left")]
    [InlineData("Scroll", "scroll")]
    public void An_extra_follows_each_move(string after, string sent)
    {
        Set(mover, "after", after);
        mover.Start();
        Pass(62);
        Assert.Equal(sent, mouse.Sent[^1]);
        Assert.Single(mouse.Sent, sent);
    }

    [Fact]
    public void The_extra_click_also_spares_deck_and_administrator_programs()
    {
        Set(mover, "after", "Click");
        mouse.Target = ClickTarget.Deck;
        mover.Start();
        Pass(62);
        Assert.DoesNotContain("Left", mouse.Sent);
    }

    [Fact]
    public void Random_waits_stay_between_the_two_limits()
    {
        Set(mover, "waiting", "Random");
        Set(mover, "movement", "Without visible movement");
        Set(mover, "wait", 20);
        Set(mover, "longest", 10);   // given the wrong way round
        mover.Start();
        Pass(300);
        Assert.InRange(mouse.Sent.Count, 14, 30);
    }

    [Fact]
    public void Battery_and_hours_pause_the_mover()
    {
        mouse.OnBattery = true;
        mover.Start();
        Pass(120);
        Assert.Empty(mouse.Sent);
        Assert.Contains("battery", mover.Status);
        Set(mover, "battery", false);
        Pass(2);
        Assert.NotEmpty(mouse.Sent);

        mouse.Sent.Clear();
        Set(mover, clock.Now.DayOfWeek.ToString().ToLowerInvariant(), false);
        Pass(120);
        Assert.Empty(mouse.Sent);
        Assert.Contains("hours", mover.Status);
    }

    [Fact]
    public void An_unexpected_fault_stops_the_tool()
    {
        clicker.Start();
        screens.Current = null!;
        Set(clicker, "place", "At a fixed point");
        Pass(0.1);
        Assert.True(clicker.IsRunning);     // settings are read at the start
        clicker.Stop();
        mover.Start();
        Pass(61);
        Assert.False(mover.IsRunning);
        Assert.Empty(hotkeys.Registered);
    }

    [Fact]
    public void A_changed_shortcut_is_shown_at_once()
    {
        var tools = Watch(out _);
        clicker.Start();
        var shown = 0;
        List<string?> told = [];
        tools.Changed += () => shown++;
        clicker.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        Assert.Null(stop.Change("Ctrl+Alt+Q"));
        Assert.Equal(1, shown);
        Assert.Contains(nameof(Tool.StopShortcut), told);
        Assert.Equal("Ctrl+Alt+Q", clicker.StopShortcut);
    }

    [Fact]
    public void A_new_wait_applies_to_the_move_being_waited_for()
    {
        Set(mover, "wait", 3600);
        mover.Start();
        Pass(10);
        Set(mover, "wait", 20);
        Pass(11);
        Assert.NotEmpty(mouse.Sent);
    }

    [Fact]
    public void Typing_during_a_move_ends_it_without_the_extra_click()
    {
        Set(mover, "distance", 500);
        Set(mover, "speed", "Slow");
        Set(mover, "after", "Click");
        mover.Start();
        Pass(61);
        var sent = mouse.Sent.Count;
        Assert.NotEqual(0, sent);
        mouse.AnyKeyDown = true;
        mouse.UserActs();
        Pass(0.1);
        mouse.AnyKeyDown = false;
        Pass(30);
        Assert.Equal(sent, mouse.Sent.Count);
    }

    [Fact]
    public void Input_just_before_the_extra_click_cancels_it()
    {
        Set(mover, "after", "Click");
        Set(mover, "speed", "Fast");
        mover.Start();
        while (mouse.Sent.Count < 2)
            Pass(0.005);
        Pass(0.1);
        mouse.UserActs();
        Pass(5);
        Assert.DoesNotContain("Left", mouse.Sent);
    }

    [Fact]
    public void A_slow_hand_is_not_pulled_back()
    {
        Set(mover, "distance", 500);
        Set(mover, "speed", "Slow");
        mover.Start();
        Pass(61);
        var sent = mouse.Sent.Count;
        for (var i = 0; i < 20; i++)
        {
            mouse.Position = mouse.Position with { Y = mouse.Position.Y + 1 };
            Pass(0.005);
        }

        Assert.InRange(mouse.Sent.Count - sent, 0, 5);
    }

    [Theory]
    [InlineData("Slow", "Side to side")]
    [InlineData("Normal", "Circle")]
    [InlineData("Fast", "Circle")]
    public void Refused_moves_are_noticed_at_every_speed(string speed, string movement)
    {
        mouse.IgnoresMoves = true;
        Set(mover, "speed", speed);
        Set(mover, "movement", movement);
        mover.Start();
        Pass(65);
        Assert.Contains("Windows", mover.Status);
    }

    [Fact]
    public void A_click_held_back_is_sent_soon_after_even_at_a_long_interval()
    {
        Set(clicker, "every", 60_000);
        mouse.Target = ClickTarget.Deck;
        clicker.Start();
        Pass(4);
        mouse.Target = ClickTarget.Normal;
        Pass(1);
        Assert.Single(mouse.Sent);
        Pass(58);
        Assert.Single(mouse.Sent);
        Pass(2);
        Assert.Equal(2, mouse.Sent.Count);
    }

    [Fact]
    public void A_fraction_of_a_click_still_ends()
    {
        Set(clicker, "count", 0.5);
        clicker.Start();
        Pass(5);
        Assert.Single(mouse.Sent);
        Assert.False(clicker.IsRunning);
    }

    [Fact]
    public void The_countdown_is_shown_at_a_long_interval()
    {
        Set(clicker, "every", 5000);
        clicker.Start();
        Pass(1.5);
        Assert.Equal("Starting in 2 seconds.", clicker.Status);
    }

    [Fact]
    public void Stopping_by_hand_is_not_undone_by_a_later_unlock()
    {
        Set(mover, "startAfterUnlock", true);
        mover.Start();
        mover.Locked();
        mover.Locked();     // sleep and lock can both arrive
        mover.Start();
        mover.Stop();
        mover.Unlocked();
        Assert.False(mover.IsRunning);
        mover.Start();
        mover.Locked();
        mover.Locked();
        mover.Unlocked();
        Assert.True(mover.IsRunning);
    }

    private RunningTools Watch(out AppCatalog catalog)
    {
        catalog = new([clicker, mover], machine);
        // Deck approves the modules it comes with when it installs them.
        catalog.Approve("auto-clicker");
        catalog.Approve("mouse-mover");
        return new(catalog);
    }

    [Fact]
    public void The_tools_keep_their_glyphs() => Assert.Equal(("\uE962", "\uE7C2"), (clicker.Descriptor.Icon, mover.Descriptor.Icon));

    [Fact]
    public void A_running_tool_stops_when_its_module_is_removed()
    {
        _ = Watch(out var catalog);
        clicker.Start();
        catalog.Remove("auto-clicker");
        Assert.False(clicker.IsRunning);
    }

    [Fact]
    public void A_tool_put_in_the_catalog_later_is_followed()
    {
        var catalog = new AppCatalog([], machine);
        var tools = new RunningTools(catalog);
        var changes = 0;
        tools.Changed += () => changes++;
        catalog.Put(clicker);
        clicker.Start();
        Assert.Equal("Auto clicker is running", tools.Summary);
        Assert.Equal(1, changes);
        catalog.SetEnabled("auto-clicker", false);
        Assert.False(clicker.IsRunning);
    }

    [Fact]
    public void What_is_running_is_summed_up_and_the_mark_can_be_turned_off()
    {
        var tools = Watch(out _);
        var changes = 0;
        tools.Changed += () => changes++;
        Assert.Null(tools.Summary);
        clicker.Start();
        Assert.Equal("Auto clicker is running", tools.Summary);
        mover.Start();
        Assert.Equal("Auto clicker and mouse mover are running", tools.Summary);
        Assert.Equal(2, changes);
        Set(clicker, "mark", false);
        Assert.Equal("Mouse mover is running", tools.Mark);
        Set(mover, "mark", false);
        Assert.Null(tools.Mark);
        Assert.Equal(4, changes);
        Assert.NotNull(tools.Summary);
    }

    [Fact]
    public void Turning_a_tool_off_stops_it_but_hiding_does_not()
    {
        _ = Watch(out var catalog);
        clicker.Start();
        catalog.SetHidden("auto-clicker", true);
        Assert.True(clicker.IsRunning);
        catalog.SetEnabled("auto-clicker", false);
        Assert.False(clicker.IsRunning);
    }

    [Fact]
    public void The_mover_starts_with_deck_only_when_asked_and_turned_on()
    {
        var tools = Watch(out var catalog);
        Assert.Null(tools.StartWithDeck());
        Assert.False(mover.IsRunning);
        Set(mover, "startWithDeck", true);
        catalog.SetEnabled("mouse-mover", false);
        Assert.Null(tools.StartWithDeck());
        Assert.False(mover.IsRunning);
        catalog.SetEnabled("mouse-mover", true);
        hotkeys.TakenByOthers.Add("Ctrl+Alt+S");
        Assert.NotNull(tools.StartWithDeck());
        hotkeys.TakenByOthers.Clear();
        Assert.Null(tools.StartWithDeck());
        Assert.True(mover.IsRunning);
    }

    [Fact]
    public void The_strip_shows_what_is_running()
    {
        _ = Watch(out var catalog);
        clicker.Start();
        var strip = new Deck.App.Toolbar.ToolbarViewModel(catalog, registry, machine, null!, new FakeWindows());
        Assert.True(strip.Apps[0].IsRunning);
        Assert.Equal("Auto clicker (Running)", strip.Apps[0].Tip);
        Assert.False(strip.Apps[1].IsRunning);
        clicker.Stop();
        mover.Start();
        Assert.False(strip.Apps[0].IsRunning);
        Assert.True(strip.Apps[1].IsRunning);
        catalog.SetHidden("mouse-mover", true);
        catalog.SetHidden("mouse-mover", false);
        Assert.True(strip.Apps[1].IsRunning);
    }

    [Fact]
    public void The_panel_offers_the_main_settings_and_one_button()
    {
        using var panel = new ToolPanelViewModel(clicker, registry.For(clicker.Descriptor));
        Assert.Equal(["every", "button", "clicks", "count", "place", "pauseOnMove"], panel.Editors.Select(e => e.Key));
        Assert.Equal("Start (3 s)", panel.ButtonText);
        panel.Editors[0].Text = "50";
        Assert.Equal(50, registry.For(clicker.Descriptor).Get<double>("every"));
        panel.ToggleCommand.Execute(null);
        Assert.True(clicker.IsRunning);
        Assert.Equal("Stop", panel.ButtonText);
        Assert.False(panel.CanEdit);
        panel.ToggleCommand.Execute(null);
        Assert.False(clicker.IsRunning);
        Assert.True(panel.CanEdit);
        Set(clicker, "delay", 5);
        Assert.Equal("Start (5 s)", panel.ButtonText);
        using var other = new ToolPanelViewModel(mover, registry.For(mover.Descriptor));
        Assert.Equal("Start", other.ButtonText);
        Assert.True(other.CanEdit);
        mover.Start();
        Assert.True(other.CanEdit);     // the mover reads its settings as it goes
    }
}

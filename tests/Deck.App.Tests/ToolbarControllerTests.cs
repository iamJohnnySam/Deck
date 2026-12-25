using Deck.App.Platform;
using Deck.App.Toolbar;
using Deck.Core.Edge;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class ToolbarControllerTests : IDisposable
{
    private static readonly MonitorInfo Left = Monitor("left", -1920);
    private static readonly MonitorInfo Right = Monitor("right", 0, primary: true);

    private readonly TempFolder folder = new();
    private readonly FakeMonitors monitors = new();
    private readonly FakePointer pointer = new();
    private readonly FakeFullScreen fullScreen = new();
    private readonly FakeSurface surface = new();
    private readonly LiveSettings<MachineSettings> settings;
    private readonly ToolbarController controller;
    private int now;

    public ToolbarControllerTests()
    {
        settings = new(new JsonFileStore(folder.Path, new ManualClock()), "machine.json");
        settings.Update(s => s with { Side = Side.Left, DwellMs = 250 });
        controller = new(monitors, pointer, fullScreen, surface, settings);
    }

    public void Dispose() => folder.Dispose();

    private static MonitorInfo Monitor(string id, int x, bool primary = false) =>
        new(id, new(x, 0, 1920, 1080), new(x, 0, 1920, 1032), 1, primary);

    private sealed class FakeMonitors : IMonitorService
    {
        public IReadOnlyList<MonitorInfo> Current { get; set; } = [Left, Right];
        public event Action? Changed { add { } remove { } }
    }

    private sealed class FakePointer : IPointerService
    {
        public PixelPoint Position { get; set; } = new(900, 500);
        public bool AnyButtonDown { get; set; }
    }

    private sealed class FakeFullScreen : IFullScreenDetector
    {
        public HashSet<string> Ids { get; } = [];
        public bool IsFullScreen(MonitorInfo monitor) => Ids.Contains(monitor.Id);
    }

    private sealed class FakeSurface : IToolbarSurface
    {
        public string? ShownOn { get; private set; }
        public bool TookFocus { get; private set; }
        public PixelRect Bounds { get; private set; }
        public bool Contains(PixelPoint point) => Bounds.Contains(point);
        public bool HasActiveInput { get; set; }

        public void Show(MonitorInfo monitor, Side side, bool takeFocus)
        {
            (ShownOn, TookFocus) = (monitor.Id, takeFocus);
            Bounds = new(monitor.WorkArea.X, monitor.WorkArea.Y, 56, monitor.WorkArea.Height);
        }

        public void Refit(MonitorInfo monitor) =>
            Bounds = new(monitor.WorkArea.X, monitor.WorkArea.Y, 56, monitor.WorkArea.Height);

        public void Hide() => ShownOn = null;
    }

    private void Run(int ms, int? x = null)
    {
        if (x is { } value)
            pointer.Position = new(value, 500);
        for (var end = now + ms; now < end; now += 10)
            controller.Tick(TimeSpan.FromMilliseconds(now));
    }

    private void Toggle() => controller.Toggle(TimeSpan.FromMilliseconds(now));

    [Fact]
    public void Mouse_open_does_not_take_focus()
    {
        Run(300, x: 0);
        Assert.Equal("right", surface.ShownOn);
        Assert.False(surface.TookFocus);
        Assert.True(controller.IsOpen);
    }

    [Fact]
    public void Shortcut_open_takes_focus_on_the_pointer_monitor()
    {
        pointer.Position = new(-500, 500);
        Toggle();
        Assert.Equal("left", surface.ShownOn);
        Assert.True(surface.TookFocus);
        Toggle();
        Assert.Null(surface.ShownOn);
    }

    [Fact]
    public void Shortcut_open_stays_while_the_pointer_is_elsewhere()
    {
        Toggle();
        Run(3000);
        Assert.Equal("right", surface.ShownOn);
    }

    [Fact]
    public void Shortcut_open_closes_when_focus_moves_away()
    {
        Toggle();
        controller.FocusLost();
        Assert.Null(surface.ShownOn);

        controller.KeepOpen = true;
        Toggle();
        controller.FocusLost();
        Assert.Equal("right", surface.ShownOn);
    }

    [Fact]
    public void Closes_after_the_pointer_leaves()
    {
        Run(300, x: 0);
        Run(300, x: 900);
        Assert.NotNull(surface.ShownOn);
        Run(200);
        Assert.Null(surface.ShownOn);
        Assert.False(controller.IsOpen);
    }

    [Fact]
    public void Full_screen_monitor_ignores_mouse_but_not_shortcut()
    {
        fullScreen.Ids.Add("right");
        Run(1000, x: 0);
        Assert.Null(surface.ShownOn);
        Toggle();
        Assert.Equal("right", surface.ShownOn);
    }

    [Fact]
    public void Disabled_monitor_and_paused_trigger_ignore_the_mouse()
    {
        settings.Update(s => s with { DisabledMonitors = ["right"] });
        Run(1000, x: 0);
        Assert.Null(surface.ShownOn);

        settings.Update(s => s with { DisabledMonitors = [] });
        controller.TriggerPaused = true;
        Run(1000);
        Assert.Null(surface.ShownOn);

        controller.TriggerPaused = false;
        Run(300);
        Assert.Equal("right", surface.ShownOn);
    }

    [Theory]
    [InlineData("menu")]
    [InlineData("keep")]
    [InlineData("input")]
    public void Open_menu_keep_open_or_active_input_prevents_closing(string reason)
    {
        Run(300, x: 0);
        controller.MenuOpen = reason == "menu";
        controller.KeepOpen = reason == "keep";
        surface.HasActiveInput = reason == "input";
        Run(3000, x: 900);
        Assert.NotNull(surface.ShownOn);

        controller.MenuOpen = controller.KeepOpen = surface.HasActiveInput = false;
        Run(500);
        Assert.Null(surface.ShownOn);
    }

    [Fact]
    public void Resting_on_another_monitor_moves_a_kept_open_toolbar()
    {
        Run(300, x: 0);
        controller.KeepOpen = true;
        Run(300, x: -1920);
        Assert.Equal("left", surface.ShownOn);
    }

    [Fact]
    public void Unplugged_monitor_closes_the_toolbar_and_it_opens_elsewhere()
    {
        Run(300, x: -1920);
        controller.KeepOpen = true;
        Assert.Equal("left", surface.ShownOn);
        monitors.Current = [Right];
        Run(10, x: 900);
        Assert.Null(surface.ShownOn);
        Run(300, x: 0);
        Assert.Equal("right", surface.ShownOn);
    }

    [Fact]
    public void Open_toolbar_follows_a_changed_resolution()
    {
        Run(300, x: 0);
        controller.KeepOpen = true;
        monitors.Current = [Left, Right with { Bounds = new(0, 0, 1280, 720), WorkArea = new(0, 0, 1280, 672) }];
        Run(10);
        Assert.Equal("right", surface.ShownOn);
        Assert.Equal(672, surface.Bounds.Height);
    }

    [Fact]
    public void Changed_settings_apply_at_once()
    {
        settings.Update(s => s with { Side = Side.Right, DwellMs = 1000 });
        Run(1500, x: 0);
        Assert.Null(surface.ShownOn);
        Run(500, x: 1919);
        Assert.Null(surface.ShownOn);
        Run(600);
        Assert.Equal("right", surface.ShownOn);
    }
}

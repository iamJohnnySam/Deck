using Deck.Core.Edge;

namespace Deck.Core.Tests.Edge;

public class EdgeTriggerTests
{
    private static readonly PixelRect LeftBounds = new(-1920, 0, 1920, 1080);
    private static readonly PixelRect RightBounds = new(0, 0, 1920, 1080);
    private static readonly MonitorInfo[] Monitors =
    [
        new("left", LeftBounds, LeftBounds, 1, false),
        new("right", RightBounds, RightBounds, 1, true),
    ];

    private readonly EdgeTrigger trigger = new();
    private EdgeOptions options = new(Side.Left, TimeSpan.FromMilliseconds(250));

    private string? At(int ms, int x, int y = 500, bool button = false) =>
        trigger.Update(new(x, y), button, TimeSpan.FromMilliseconds(ms), Monitors, options);

    [Fact]
    public void Rest_250ms_at_left_edge_opens_once()
    {
        Assert.Null(At(0, 0));
        Assert.Null(At(249, 0));
        Assert.Equal("right", At(250, 0));
        Assert.Null(At(600, 0));
    }

    [Fact]
    public void Opens_again_after_leaving_the_band()
    {
        At(0, 0);
        Assert.Equal("right", At(250, 0));
        At(300, 50);
        At(400, 0);
        Assert.Equal("right", At(650, 0));
    }

    [Fact]
    public void Shared_edge_belongs_to_the_monitor_under_the_pointer()
    {
        options = options with { Side = Side.Right };
        At(0, -1);
        Assert.Equal("left", At(250, -1));
    }

    [Fact]
    public void Crossing_the_shared_edge_does_not_open()
    {
        Assert.Null(At(0, 0));
        Assert.Null(At(30, -40));
        Assert.Null(At(300, -200));
    }

    [Theory]
    [InlineData(Side.Left, 1, true)]
    [InlineData(Side.Left, 2, false)]
    [InlineData(Side.Right, 1918, true)]
    [InlineData(Side.Right, 1917, false)]
    public void Third_pixel_is_outside_the_band(Side side, int x, bool opens)
    {
        options = options with { Side = side };
        At(0, x);
        Assert.Equal(opens ? "right" : null, At(1000, x));
    }

    [Theory]
    [InlineData(Side.Top, 1, true)]
    [InlineData(Side.Top, 2, false)]
    [InlineData(Side.Bottom, 1078, true)]
    [InlineData(Side.Bottom, 1077, false)]
    public void Top_and_bottom_edges_open_too(Side side, int y, bool opens)
    {
        options = options with { Side = side };
        At(0, 900, y);
        Assert.Equal(opens ? "right" : null, At(1000, 900, y));
    }

    [Fact]
    public void Along_the_bottom_the_zone_and_drift_are_measured_sideways()
    {
        options = options with { Side = Side.Bottom, ZoneStart = 0.25, ZoneEnd = 0.75 };
        At(0, 100, 1079);
        Assert.Null(At(300, 100, 1079));
        At(400, 900, 1079);
        Assert.Null(At(700, 920, 1079));
        Assert.Equal("right", At(950, 920, 1079));
    }

    [Fact]
    public void Bottom_edge_works_below_a_taskbar()
    {
        MonitorInfo[] monitors = [new("one", RightBounds, RightBounds with { Height = 1032 }, 1, true)];
        options = options with { Side = Side.Bottom };
        trigger.Update(new(900, 1079), false, TimeSpan.Zero, monitors, options);
        Assert.Equal("one", trigger.Update(new(900, 1079), false, TimeSpan.FromMilliseconds(300), monitors, options));
    }

    [Fact]
    public void Pressing_a_button_at_the_edge_blocks_until_the_pointer_leaves()
    {
        At(0, 0, button: true);
        Assert.Null(At(1000, 0, button: true));
        Assert.Null(At(1010, 0));
        Assert.Null(At(5000, 0));
        At(5010, 50);
        At(5020, 0);
        Assert.Equal("right", At(5270, 0));
    }

    [Fact]
    public void Dragging_a_scrollbar_at_the_right_edge_never_opens()
    {
        options = options with { Side = Side.Right };
        At(0, 1919, 200);
        for (var i = 1; i <= 20; i++)
            Assert.Null(At(100 + i * 50, 1919, 200 + i * 20, button: true));
        Assert.Null(At(1200, 1919, 600));
        Assert.Null(At(3000, 1919, 600));
    }

    [Fact]
    public void Dragging_in_from_elsewhere_blocks_until_the_pointer_leaves()
    {
        At(0, 900, button: true);
        At(50, 0, button: true);
        Assert.Null(At(100, 0));
        Assert.Null(At(2000, 0));
    }

    [Fact]
    public void Sliding_along_the_edge_does_not_open()
    {
        for (var i = 0; i <= 10; i++)
            Assert.Null(At(i * 100, 0, 300 + i * 9));
    }

    [Fact]
    public void Small_jitter_still_counts_as_resting()
    {
        At(0, 0, 500);
        At(100, 1, 508);
        Assert.Equal("right", At(250, 0, 492));
    }

    [Fact]
    public void Resting_beside_the_taskbar_does_not_open()
    {
        MonitorInfo[] monitors = [new("one", RightBounds, RightBounds with { Height = 1032 }, 1, true)];
        string? Rest(int ms, int y) => trigger.Update(new(0, y), false, TimeSpan.FromMilliseconds(ms), monitors, options);
        Rest(0, 1079);
        Assert.Null(Rest(1000, 1079));
        Rest(1010, 1031);
        Assert.Equal("one", Rest(1260, 1031));
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(540, true)]
    public void Outside_the_zone_does_not_open(int y, bool opens)
    {
        options = options with { ZoneStart = 0.25, ZoneEnd = 0.75 };
        At(0, 0, y);
        Assert.Equal(opens ? "right" : null, At(300, 0, y));
    }
}

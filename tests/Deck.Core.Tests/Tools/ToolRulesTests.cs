using Deck.Core.Edge;
using Deck.Core.Tools;

namespace Deck.Core.Tests.Tools;

public class ToolRulesTests
{
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);
    private static ClickPlan Plan(int every = 100, int count = 0) => new(MouseButton.Left, false, Ms(every), count, null);

    [Fact]
    public void Clicks_keep_an_even_pace_when_a_check_comes_a_little_late()
    {
        var run = new ClickRun(Plan(), Ms(3000));
        Assert.False(run.IsDue(Ms(2999)));
        Assert.True(run.IsDue(Ms(3004)));
        run.Took(Ms(3004), true);
        Assert.Equal(Ms(3100), run.NextAt);
        Assert.False(run.IsDue(Ms(3099)));
    }

    [Fact]
    public void Missed_clicks_are_not_made_up_after_sleep()
    {
        var run = new ClickRun(Plan(), Ms(0));
        run.Took(Ms(60_000), true);
        Assert.Equal(Ms(60_100), run.NextAt);
        Assert.Equal(1, run.Done);
    }

    [Fact]
    public void Count_ends_the_run_and_only_real_clicks_are_counted()
    {
        var run = new ClickRun(Plan(count: 2), Ms(0));
        run.Took(Ms(0), true);
        run.Took(Ms(100), false);
        Assert.False(run.IsFinished);
        run.Took(Ms(200), true);
        Assert.True(run.IsFinished);
        Assert.False(run.IsDue(Ms(300)));
    }

    [Fact]
    public void A_shorter_pause_applies_from_the_next_click()
    {
        var run = new ClickRun(Plan(60_000), Ms(0));
        run.Took(Ms(0), true);
        run.Plan = Plan(100);
        Assert.True(run.IsDue(Ms(100)));
        Assert.False(run.IsDue(Ms(99)));
    }

    private static readonly HashSet<DayOfWeek> Weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    [Theory]
    [InlineData(9, 17, "2026-01-05T09:00", true)]   // a Monday
    [InlineData(9, 17, "2026-01-05T17:00", false)]
    [InlineData(9, 17, "2026-01-04T12:00", false)]  // a Sunday
    [InlineData(0, 24, "2026-01-05T23:59", true)]
    [InlineData(9, 9, "2026-01-05T03:00", true)]    // the same time means all day
    [InlineData(22, 6, "2026-01-05T23:00", true)]
    [InlineData(22, 6, "2026-01-05T05:00", false)]  // belongs to Sunday
    [InlineData(22, 6, "2026-01-10T05:00", true)]   // Saturday morning belongs to Friday
    [InlineData(22, 6, "2026-01-10T23:00", false)]
    public void Hours_are_followed(int from, int until, string at, bool expected) =>
        Assert.Equal(expected, new ActiveHours(Weekdays, TimeSpan.FromHours(from), TimeSpan.FromHours(until))
            .Includes(DateTime.Parse(at, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Decks_own_input_is_not_the_user_but_later_input_is()
    {
        var watch = new IdleWatch();
        watch.Observe(Ms(1000));
        watch.Sent(Ms(5000));
        watch.Observe(Ms(5010));
        Assert.Equal(Ms(1000), watch.LastReal);
        watch.Observe(Ms(5010));
        Assert.Equal(Ms(1000), watch.LastReal);
        watch.Observe(Ms(5200));
        Assert.Equal(Ms(5200), watch.LastReal);
    }

    private static readonly PixelRect Screen = new(-1920, 0, 1920, 1080);

    [Theory]
    [CombinatorialPatterns]
    public void Every_path_returns_to_where_it_began_and_stays_on_the_screen(MovePattern pattern, int x, int y)
    {
        var origin = new PixelPoint(x, y);
        foreach (var step in new[] { 2, 8, int.MaxValue })
        {
            var points = MovePath.Points(pattern, 50, origin, Screen, step, new Random(4));
            Assert.Equal(origin, points[^1]);
            Assert.Contains(points, p => p != origin);
            Assert.All(points, p => Assert.True(Screen.Contains(p), $"{p}"));
            Assert.All(points, p => Assert.True(Math.Abs(p.X - x) <= 50 && Math.Abs(p.Y - y) <= 50, $"{p}"));
        }
    }

    [Fact]
    public void A_slower_step_gives_more_points() =>
        Assert.True(MovePath.Points(MovePattern.SideToSide, 100, new(-500, 500), Screen, 2, new Random(1)).Count
            > 3 * MovePath.Points(MovePattern.SideToSide, 100, new(-500, 500), Screen, 10, new Random(1)).Count);

    [Theory]
    [InlineData(0, 1920)]
    [InlineData(-1920, 5760)]
    [InlineData(-2560, 7680)]
    [InlineData(0, 1366)]
    public void Windows_turns_the_coordinate_back_into_the_same_pixel(int start, int size)
    {
        for (var pixel = start; pixel < start + size; pixel++)
        {
            var absolute = ScreenCoordinate.ToAbsolute(pixel, start, size);
            Assert.InRange(absolute, 0, 65535);
            Assert.Equal(pixel, start + (int)((long)absolute * size / 65536));
        }
    }
}

public sealed class CombinatorialPatternsAttribute : Xunit.v3.DataAttribute
{
    public override ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetData(System.Reflection.MethodInfo testMethod, Xunit.Sdk.DisposalTracker disposalTracker) =>
        new([.. from pattern in Enum.GetValues<MovePattern>()
            from corner in new[] { (-1000, 500), (-1920, 0), (-1, 1079) }
            select new TheoryDataRow<MovePattern, int, int>(pattern, corner.Item1, corner.Item2)]);

    public override bool SupportsDiscoveryEnumeration() => true;
}

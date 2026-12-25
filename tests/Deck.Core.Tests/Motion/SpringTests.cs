using Deck.Core.Motion;
using Deck.Core.Settings;

namespace Deck.Core.Tests.Motion;

public class SpringTests
{
    private static readonly Spring Bouncy = new(16, 0.6);
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    [Theory]
    [InlineData(0.6)]
    [InlineData(1)]
    [InlineData(1.8)]
    public void Starts_where_it_was_and_ends_on_the_target(double damping)
    {
        var value = new SpringValue(10);
        value.Go(50, new(16, damping), Ms(0));
        Assert.Equal(10, value.At(Ms(0)), 6);
        Assert.Equal(50, value.At(Ms(5000)));
        Assert.False(value.IsMoving);
    }

    [Fact]
    public void Only_a_loose_spring_passes_the_target()
    {
        Assert.True(Highest(Bouncy) > 101);
        Assert.True(Highest(new(16, 1)) <= 100);

        static double Highest(Spring spring)
        {
            var value = new SpringValue(0);
            value.Go(100, spring, Ms(0));
            return Enumerable.Range(0, 200).Max(i => value.At(Ms(i * 10)));
        }
    }

    [Fact]
    public void Turning_back_half_way_keeps_place_and_speed()
    {
        var value = new SpringValue(0);
        value.Go(100, Bouncy, Ms(0));
        var (before, there) = (value.At(Ms(59)), value.At(Ms(60)));
        value.Go(0, Bouncy, Ms(60));
        Assert.Equal(there, value.At(Ms(60)), 6);
        Assert.Equal(there - before, value.At(Ms(61)) - there, 0.2);
        Assert.Equal(0, value.At(Ms(5000)));
    }

    [Fact]
    public void Waits_for_its_delay_first()
    {
        var value = new SpringValue(5);
        value.Go(9, Bouncy, Ms(0), delay: Ms(100));
        Assert.Equal(5, value.At(Ms(99)));
        Assert.True(value.IsMoving);
        Assert.NotEqual(5, value.At(Ms(150)));
    }

    [Fact]
    public void Without_a_spring_it_is_there_at_once()
    {
        var value = new SpringValue(5);
        value.Go(9, null, Ms(0), delay: Ms(100));
        Assert.Equal(9, value.At(Ms(0)));
        Assert.False(value.IsMoving);
    }

    [Fact]
    public void A_push_leaves_and_comes_back()
    {
        var value = new SpringValue(0);
        value.Push(-200, Bouncy, Ms(0));
        Assert.True(value.At(Ms(40)) < -2);
        Assert.Equal(0, value.At(Ms(5000)));
    }

    [Fact]
    public void Choices_change_bounce_and_speed_and_can_stop_movement()
    {
        var normal = new MotionChoice(MotionFeel.Springy, MotionSpeed.Normal, true);
        Assert.True(normal.Grow!.Value.Damping < 1);
        Assert.Equal(1, normal.Leave!.Value.Damping);
        Assert.Equal(1, (normal with { Feel = MotionFeel.Calm }).Grow!.Value.Damping);
        Assert.True((normal with { Speed = MotionSpeed.Snappy }).Grow!.Value.Frequency > normal.Grow!.Value.Frequency);
        Assert.True((normal with { Speed = MotionSpeed.Relaxed }).Grow!.Value.Frequency < normal.Grow!.Value.Frequency);
        Assert.Null((normal with { IsOn = false }).Grow);
    }
}

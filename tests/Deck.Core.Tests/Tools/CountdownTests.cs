using Deck.Core.Tools;

namespace Deck.Core.Tests.Tools;

public class CountdownTests
{
    private readonly Countdown timer = new();
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Counts_down_and_finishes_once()
    {
        timer.Start(S(60), S(100));
        Assert.Equal((CountdownState.Running, S(50)), (timer.State, timer.Left(S(110))));
        Assert.False(timer.Update(S(159)));
        Assert.True(timer.Update(S(160)));
        Assert.False(timer.Update(S(161)));
        Assert.Equal((CountdownState.Finished, TimeSpan.Zero), (timer.State, timer.Left(S(170))));
    }

    [Fact]
    public void Paused_time_does_not_count()
    {
        timer.Start(S(60), S(0));
        timer.Pause(S(20));
        Assert.Equal((CountdownState.Paused, S(40)), (timer.State, timer.Left(S(500))));
        Assert.False(timer.Update(S(500)));
        timer.Resume(S(1000));
        Assert.Equal(S(30), timer.Left(S(1010)));
        Assert.True(timer.Update(S(1040)));
    }

    [Fact]
    public void More_time_goes_on_a_running_paused_or_finished_timer()
    {
        timer.Start(S(60), S(0));
        timer.Add(S(60), S(10));
        Assert.Equal((S(110), S(120)), (timer.Left(S(10)), timer.Length));
        timer.Pause(S(10));
        timer.Add(S(60), S(20));
        Assert.Equal((CountdownState.Paused, S(170)), (timer.State, timer.Left(S(20))));
        timer.Resume(S(20));
        timer.Update(S(190));
        timer.Add(S(300), S(200));
        Assert.Equal((CountdownState.Running, S(300), S(300)), (timer.State, timer.Left(S(200)), timer.Length));
    }

    [Fact]
    public void Calls_that_do_not_fit_change_nothing()
    {
        timer.Pause(S(1));
        timer.Resume(S(1));
        timer.Add(S(5), S(1));
        Assert.Equal(CountdownState.Ready, timer.State);
        timer.Start(S(60), S(0));
        timer.Resume(S(30));
        Assert.Equal(S(30), timer.Left(S(30)));
        timer.Start(TimeSpan.Zero, S(30));
        Assert.Equal(S(30), timer.Left(S(30)));
        timer.Reset();
        Assert.Equal((CountdownState.Ready, S(0)), (timer.State, timer.Left(S(40))));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(0.2, "0:01")]
    [InlineData(59, "0:59")]
    [InlineData(59.5, "1:00")]
    [InlineData(300, "5:00")]
    [InlineData(3600, "1:00:00")]
    [InlineData(90061, "25:01:01")]
    public void Shows_the_seconds_that_are_left(double seconds, string expected) => Assert.Equal(expected, Countdown.Show(S(seconds)));
}

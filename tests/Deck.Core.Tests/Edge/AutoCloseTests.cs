using Deck.Core.Edge;

namespace Deck.Core.Tests.Edge;

public class AutoCloseTests
{
    private readonly AutoClose close = new(TimeSpan.FromMilliseconds(400));

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void Closes_400ms_after_leaving()
    {
        close.Opened(false, Ms(0));
        Assert.False(close.Update(true, false, Ms(1000)));
        Assert.False(close.Update(false, false, Ms(1100)));
        Assert.False(close.Update(false, false, Ms(1499)));
        Assert.True(close.Update(false, false, Ms(1500)));
    }

    [Fact]
    public void Hold_prevents_closing_and_release_restarts_the_delay()
    {
        close.Opened(false, Ms(0));
        Assert.False(close.Update(false, true, Ms(5000)));
        Assert.False(close.Update(false, false, Ms(5010)));
        Assert.False(close.Update(false, false, Ms(5409)));
        Assert.True(close.Update(false, false, Ms(5410)));
    }

    [Fact]
    public void Returning_restarts_the_delay()
    {
        close.Opened(false, Ms(0));
        close.Update(false, false, Ms(100));
        Assert.False(close.Update(true, false, Ms(400)));
        Assert.False(close.Update(false, false, Ms(450)));
        Assert.False(close.Update(false, false, Ms(849)));
        Assert.True(close.Update(false, false, Ms(850)));
    }

    [Fact]
    public void Keyboard_open_waits_until_pointer_has_entered()
    {
        close.Opened(true, Ms(0));
        Assert.False(close.Update(false, false, Ms(5000)));
        Assert.False(close.Update(true, false, Ms(5100)));
        Assert.False(close.Update(false, false, Ms(5200)));
        Assert.True(close.Update(false, false, Ms(5600)));
    }
}

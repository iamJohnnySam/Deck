using Deck.App.Toolbar;

namespace Deck.App.Tests;

public class MenuHoldTests
{
    private readonly object first = new();
    private readonly object second = new();
    private readonly MenuHold hold;
    private bool open;

    public MenuHoldTests() => hold = new(value => open = value);

    [Fact]
    public void Late_close_of_the_previous_menu_keeps_holding()
    {
        hold.Opened(first);
        hold.Opened(second);
        hold.Closed(first, reopened: false);
        Assert.True(open);
        hold.Closed(second, reopened: false);
        Assert.False(open);
    }

    [Fact]
    public void Late_close_of_a_menu_that_was_opened_again_keeps_holding()
    {
        hold.Opened(first);
        hold.Opened(first);
        hold.Closed(first, reopened: true);
        Assert.True(open);
        hold.Closed(first, reopened: false);
        Assert.False(open);
    }
}

using Deck.Core.Edge;

namespace Deck.Core.Tests.Edge;

public class PanelPlacementTests
{
    private static readonly Box Area = new(0, 0, 1000, 800);

    [Theory]
    [InlineData(Side.Right, 950, 380, 590, 250)]
    [InlineData(Side.Left, 10, 380, 70, 250)]
    [InlineData(Side.Top, 480, 10, 330, 70)]
    [InlineData(Side.Bottom, 480, 750, 330, 430)]
    public void Opens_beside_the_bar_and_centred_on_its_icon(Side side, double itemX, double itemY, double left, double top)
    {
        var bar = side switch
        {
            Side.Right => new Box(940, 0, 60, 800),
            Side.Left => new(0, 0, 60, 800),
            Side.Top => new(0, 0, 1000, 60),
            _ => new(0, 740, 1000, 60),
        };
        Assert.Equal(new(left, top, 340, 300), PanelPlacement.Place(side, bar, new(itemX, itemY, 40, 40), 340, 300, Area, 10));
    }

    [Theory]
    [InlineData(5, 10)]
    [InlineData(780, 490)]
    public void Stays_on_the_screen(double itemY, double top) =>
        Assert.Equal(top, PanelPlacement.Place(Side.Right, new(940, 0, 60, 800), new(950, itemY, 40, 15), 340, 300, Area, 10).Y);

    [Fact]
    public void Keeps_its_top_when_it_changes_height_until_it_would_leave_the_screen()
    {
        Assert.Equal(200, PanelPlacement.Place(Side.Right, new(940, 0, 60, 800), new(950, 390, 40, 40), 340, 100, Area, 10, start: 200).Y);
        Assert.Equal(90, PanelPlacement.Place(Side.Right, new(940, 0, 60, 800), new(950, 390, 40, 40), 340, 700, Area, 10, start: 200).Y);
    }

    [Fact]
    public void Larger_than_the_screen_starts_at_the_top() =>
        Assert.Equal(10, PanelPlacement.Place(Side.Right, new(940, 0, 60, 800), new(950, 390, 40, 40), 340, 2000, Area, 10).Y);
}

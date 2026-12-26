using Deck.Core.Pill;

namespace Deck.Core.Tests.Pill;

public class PillBoardTests
{
    private static readonly PillCard Music = new("music", "m", "Song", PillUrgency.Quiet);
    private static readonly PillCard Tool = new("clicker", "c", "Auto clicker", PillUrgency.Steady) { ShowsOverFullScreen = true };
    private static readonly PillCard Timer = new("timer", "t", "4:59", PillUrgency.Steady);
    private static readonly PillCard Volume = new("volume", "v", "Volume", PillUrgency.Brief);
    private static readonly PillCard Reminder = new("note", "r", "Call back", PillUrgency.Insisting);

    private readonly PillBoard board = new();
    private bool isFullScreen;
    private bool tucks = true;

    private (PillShape Shape, string Cards) At(double seconds, bool over, params PillCard[] cards)
    {
        var view = board.Update(cards, over, isFullScreen, tucks, TimeSpan.FromSeconds(seconds));
        return (view.Shape, string.Join(' ', view.Cards.Select(c => c.Id)));
    }

    [Fact]
    public void Nothing_to_tell_is_nothing_on_the_screen()
    {
        Assert.Equal((PillShape.Away, ""), At(0, false));
        Assert.Equal((PillShape.Away, ""), At(9, true));
    }

    [Fact]
    public void Most_important_comes_first_and_equals_keep_their_order() =>
        Assert.Equal((PillShape.Small, "volume clicker timer music"), At(0, false, Music, Tool, Timer, Volume));

    [Fact]
    public void Quiet_news_tucks_away_and_comes_back_when_it_changes()
    {
        Assert.Equal(PillShape.Small, At(0, false, Music).Shape);
        Assert.Equal(PillShape.Small, At(3.9, false, Music).Shape);
        Assert.Equal(PillShape.Tucked, At(4, false, Music).Shape);
        Assert.Equal(PillShape.Small, At(60, false, Music with { Title = "Next song" }).Shape);
        Assert.Equal(PillShape.Tucked, At(64, false, Music with { Title = "Next song" }).Shape);
    }

    [Fact]
    public void Only_a_new_title_is_news()
    {
        At(0, false, Music);
        Assert.Equal(PillShape.Tucked, At(5, false, Music with { Detail = "Paused", Level = 0.4 }).Shape);
    }

    [Fact]
    public void A_card_that_left_and_returned_is_news()
    {
        At(0, false, Music);
        At(10, false);
        Assert.Equal(PillShape.Small, At(20, false, Music).Shape);
    }

    [Fact]
    public void Nothing_tucks_away_when_that_is_turned_off_or_something_goes_on()
    {
        tucks = false;
        At(0, false, Music);
        Assert.Equal(PillShape.Small, At(60, false, Music).Shape);
        tucks = true;
        At(61, false, Music, Timer);
        Assert.Equal(PillShape.Small, At(120, false, Music, Timer).Shape);
    }

    [Fact]
    public void Opens_once_the_pointer_rests_on_it_and_closes_a_little_after_it_leaves()
    {
        Assert.Equal(PillShape.Small, At(0, true, Timer).Shape);
        Assert.Equal(PillShape.Small, At(0.1, true, Timer).Shape);
        Assert.Equal((PillShape.Open, "timer music"), At(0.2, true, Music, Timer));
        Assert.Equal(PillShape.Open, At(0.3, false, Timer).Shape);
        Assert.Equal(PillShape.Open, At(0.5, true, Timer).Shape);
        Assert.Equal(PillShape.Open, At(0.6, false, Timer).Shape);
        Assert.Equal(PillShape.Small, At(1.1, false, Timer).Shape);
    }

    [Fact]
    public void Passing_over_it_does_not_open_it()
    {
        At(0, true, Timer);
        At(0.1, false, Timer);
        Assert.Equal(PillShape.Small, At(0.2, true, Timer).Shape);
    }

    [Fact]
    public void Tucked_music_opens_under_the_pointer()
    {
        At(0, false, Music);
        At(10, false, Music);
        At(11, true, Music);
        Assert.Equal((PillShape.Open, "music"), At(11.2, true, Music));
    }

    [Fact]
    public void A_moment_of_volume_does_not_open_or_join_an_open_pill()
    {
        At(0, true, Volume);
        Assert.Equal((PillShape.Small, "volume"), At(1, true, Volume));
        Assert.Equal((PillShape.Open, "timer"), At(2, true, Volume, Timer));
    }

    [Fact]
    public void Insisting_opens_it_alone_and_the_pointer_brings_the_rest()
    {
        Assert.Equal((PillShape.Open, "note"), At(0, false, Music, Timer, Reminder));
        At(1, true, Music, Timer, Reminder);
        Assert.Equal((PillShape.Open, "note timer music"), At(1.2, true, Music, Timer, Reminder));
    }

    [Fact]
    public void Over_a_full_screen_window_only_what_must_stay_shows()
    {
        isFullScreen = true;
        Assert.Equal(PillShape.Away, At(0, false, Music, Reminder, Volume).Shape);
        Assert.Equal((PillShape.Small, "clicker"), At(1, false, Music, Reminder, Tool));
        isFullScreen = false;
        Assert.Equal((PillShape.Open, "note"), At(2, false, Reminder));
    }
}

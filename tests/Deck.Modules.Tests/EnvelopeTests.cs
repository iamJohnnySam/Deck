using Deck.Core.Tests;
using Deck.Modules.RemoteAccess;

namespace Deck.Modules.Tests;

public class EnvelopeTests
{
    private readonly ManualClock clock = new();

    private Envelope Box(string passphrase = "correct horse", string repository = "someone/pcs") => new(passphrase, repository, clock);

    [Fact]
    public void A_sealed_letter_opens_with_the_same_passphrase()
    {
        var letter = Box().Open(Box().Seal("offer", "{\"sdp\":1}"));

        Assert.NotNull(letter);
        Assert.Equal("offer", letter.Kind);
        Assert.Equal("{\"sdp\":1}", letter.Body);
        Assert.Equal(clock.Now, letter.At);
    }

    [Fact]
    public void Another_passphrase_cannot_open_it() => Assert.Null(Box("wrong").Open(Box().Seal("offer", "x")));

    [Fact]
    public void Another_repository_cannot_open_it() => Assert.Null(Box(repository: "someone/other").Open(Box().Seal("offer", "x")));

    [Fact]
    public void An_altered_letter_is_ignored()
    {
        var text = Box().Seal("offer", "some body that is long enough");
        var middle = text.Length / 2;
        var altered = text[..middle] + (text[middle] == 'A' ? 'B' : 'A') + text[(middle + 1)..];

        Assert.Null(Box().Open(altered));
    }

    [Fact]
    public void A_letter_opened_once_is_ignored_the_second_time()
    {
        var box = Box();
        var text = box.Seal("offer", "x");

        Assert.NotNull(box.Open(text));
        Assert.Null(box.Open(text));
    }

    [Fact]
    public void A_letter_older_than_two_minutes_is_ignored()
    {
        var text = Box().Seal("offer", "x");
        clock.Now += TimeSpan.FromSeconds(121);

        Assert.Null(Box().Open(text));
    }

    [Fact]
    public void A_letter_from_more_than_two_minutes_ahead_is_ignored()
    {
        var text = Box().Seal("offer", "x");
        clock.Now -= TimeSpan.FromSeconds(121);

        Assert.Null(Box().Open(text));
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("deck1:%%%")]
    [InlineData("deck1:")]
    [InlineData("deck1:AAAA")]
    public void Text_that_is_not_a_letter_is_ignored(string text) => Assert.Null(Box().Open(text));
}

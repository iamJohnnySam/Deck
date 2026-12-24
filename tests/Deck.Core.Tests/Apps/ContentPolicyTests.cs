using Deck.Core.Apps;

namespace Deck.Core.Tests.Apps;

public sealed class ContentPolicyTests : IDisposable
{
    private const string Own = "https://com.example.timer.deck-app.invalid";
    private static readonly AppManifest Offline = AppManifest.Parse(AppManifestTests.Timer, out _)!;
    private static readonly AppManifest Online = Offline with { Network = ["api.example.com"] };
    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public void Each_app_has_an_origin_of_its_own() => Assert.Equal(Own, ContentPolicy.Origin("com.example.timer"));

    [Theory]
    [InlineData("https://com.example.timer.deck-app.invalid/a.js", true)]
    [InlineData("https://api.example.com/v1?q=1", true)]
    [InlineData("data:text/plain,hi", true)]
    [InlineData("blob:https://com.example.timer.deck-app.invalid/123", true)]
    [InlineData("http://api.example.com/", false)]
    [InlineData("https://api.example.com:8443/", false)]
    [InlineData("https://example.com/", false)]
    [InlineData("https://api.example.com.evil.com/", false)]
    [InlineData("https://user@evil.com/api.example.com", false)]
    [InlineData("https://com.example.other.deck-app.invalid/", false)]
    [InlineData("http://com.example.timer.deck-app.invalid/", false)]
    [InlineData("http://127.0.0.1/", false)]
    [InlineData("file:///C:/Windows/win.ini", false)]
    [InlineData("edge://settings", false)]
    public void Only_the_app_itself_and_listed_hosts_can_be_reached(string address, bool allowed) =>
        Assert.Equal(allowed, ContentPolicy.IsAllowed(new Uri(address), Online));

    [Fact]
    public void Nothing_outside_is_allowed_when_no_host_is_listed() =>
        Assert.False(ContentPolicy.IsAllowed(new Uri("https://api.example.com/"), Offline));

    [Theory]
    [InlineData("https://com.example.timer.deck-app.invalid/x", true)]
    [InlineData("https://api.example.com/", false)]
    [InlineData("data:text/html,hi", false)]
    public void Only_its_own_pages_can_be_opened(string address, bool own) =>
        Assert.Equal(own, ContentPolicy.IsOwn(new Uri(address), Online));

    [Fact]
    public void Header_names_the_listed_hosts_and_blocks_the_rest()
    {
        var rules = ContentPolicy.Header(Online).Split("; ").ToDictionary(r => r.Split(' ')[0], r => r[(r.IndexOf(' ') + 1)..]);
        Assert.Equal("'self' data: blob: https://api.example.com wss://api.example.com", rules["connect-src"]);
        Assert.Equal("'self' data: blob: https://api.example.com", rules["img-src"]);
        Assert.Equal("'self' 'unsafe-inline'", rules["script-src"]);
        Assert.Equal("'none'", rules["frame-src"]);
        Assert.Equal("'none'", rules["form-action"]);
        Assert.Equal("'block'", rules["webrtc"]);
        Assert.Equal("'self' data: blob:", rules["default-src"]);
        Assert.DoesNotContain("example.com", ContentPolicy.Header(Offline));
    }

    [Theory]
    [InlineData("/index.html", true)]
    [InlineData("/index.html?x=1#top", true)]
    [InlineData("/js/my%20app.js", true)]
    [InlineData("/missing.js", false)]
    [InlineData("/", false)]
    [InlineData("/%2e%2e/secret.txt", false)]
    [InlineData("/..%2fsecret.txt", false)]
    [InlineData("/..%5csecret.txt", false)]
    [InlineData("/js/..%2f..%2fsecret.txt", false)]
    [InlineData("/C:%5cWindows%5cwin.ini", false)]
    [InlineData("//server/share/x", false)]
    public void Only_files_inside_the_app_are_served(string path, bool served)
    {
        folder.Write("secret.txt", "s");
        folder.Write("app/index.html", "x");
        folder.Write("app/js/my app.js", "x");
        var file = ContentPolicy.FileFor(new Uri(Own + path), new(Offline, folder["app"]));
        Assert.Equal(served, file is not null);
        if (file is not null)
            Assert.True(File.Exists(file));
    }

    [Theory]
    [InlineData("a.html", "text/html; charset=utf-8")]
    [InlineData("a.JS", "text/javascript; charset=utf-8")]
    [InlineData("a.css", "text/css; charset=utf-8")]
    [InlineData("a.svg", "image/svg+xml")]
    [InlineData("a.unknown", "application/octet-stream")]
    public void Files_are_sent_with_their_type(string file, string type) => Assert.Equal(type, ContentPolicy.TypeOf(file));
}

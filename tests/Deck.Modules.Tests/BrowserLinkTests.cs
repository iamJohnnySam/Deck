using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Deck.Core.Tests;
using Deck.Modules.VideoDownloader;

namespace Deck.Modules.Tests;

public sealed class BrowserLinkTests : IDisposable
{
    private const string Key = "the key";
    private readonly HttpClient web = new();
    private readonly List<VideoSource> got = [];
    private readonly int port = FreePort();
    private readonly BrowserLink link;
    private string? refusal;

    public BrowserLinkTests()
    {
        link = new(Key, source =>
        {
            got.Add(source);
            return refusal;
        }, () => { }, port);
        Assert.Null(link.Start());
    }

    public void Dispose()
    {
        link.Dispose();
        web.Dispose();
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private async Task<(HttpStatusCode Status, string Body)> Send(string body, string? key = Key, string? origin = "chrome-extension://abc", string path = "/download", string? host = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}{path}") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (key is not null)
            request.Headers.Add(BrowserLink.KeyHeader, key);
        if (origin is not null)
            request.Headers.Add("Origin", origin);
        request.Headers.Host = host;
        request.Headers.UserAgent.ParseAdd("Browser/1");
        using var answer = await web.SendAsync(request);
        return (answer.StatusCode, await answer.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_add_on_sends_a_page_or_a_stream()
    {
        Assert.Equal(HttpStatusCode.OK, (await Send("""{"link":"https://a.example/"}""")).Status);
        Assert.Equal(HttpStatusCode.OK, (await Send("""{"link":"https://cdn.example/a.mp3","page":"https://a.example/","title":"T","sound":true}""")).Status);
        Assert.Equal([new("https://a.example/"), new("https://cdn.example/a.mp3", "https://a.example/", "T", "Browser/1", true)], got);
    }

    [Fact]
    public async Task A_download_can_be_incognito()
    {
        await Send("""{"link":"https://a.example/","private":true}""");
        Assert.Equal([new("https://a.example/", IsPrivate: true)], got);
    }

    [Fact]
    public async Task Nothing_else_can()
    {
        const string body = """{"link":"https://a.example/"}""";
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(body, key: "wrong")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(body, key: null)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(body, origin: "https://a.example")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(body, origin: null)).Status);
        Assert.NotEqual(HttpStatusCode.OK, (await Send(body, host: $"evil.example:{port}")).Status);
        Assert.Empty(got);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("""{"link":"file:///C:/secret"}""")]
    [InlineData("""{"link":5}""")]
    public async Task What_is_no_web_address_is_refused(string body)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(body)).Status);
        Assert.Empty(got);
    }

    [Fact]
    public async Task Says_why_it_could_not_start()
    {
        refusal = "Not now.";
        var (status, body) = await Send("""{"link":"https://a.example/"}""");
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("Not now.", body, StringComparison.Ordinal);
    }

    [Fact]
    public void A_port_in_use_is_said()
    {
        using var second = new BrowserLink(Key, _ => null, () => { }, port);
        Assert.Contains("another program", second.Start(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_can_stop_and_start_again()
    {
        link.Stop();
        await Assert.ThrowsAsync<HttpRequestException>(() => Send("{}"));
        Assert.Null(link.Start());
        Assert.Equal(HttpStatusCode.OK, (await Send("{}", path: "/hello")).Status);
    }

    [Fact]
    public void The_add_on_is_written_with_this_PCs_key()
    {
        using var folder = new TempFolder();
        var addOn = new EdgeAddOn(folder.Path);
        addOn.Refresh(1);
        Assert.False(Directory.Exists(addOn.Folder));
        addOn.Write(4321);
        Assert.Equal(addOn.Key(), new EdgeAddOn(folder.Path).Key());
        var config = File.ReadAllText(Path.Combine(addOn.Folder, "config.js"));
        Assert.Contains($"\"{addOn.Key()}\"", config, StringComparison.Ordinal);
        Assert.Contains("http://127.0.0.1:4321", config, StringComparison.Ordinal);
        foreach (var name in new[] { "manifest.json", "background.js", "find.js", "deck.js", "popup.html", "popup.js", "icon16.png", "icon128.png" })
            Assert.True(File.Exists(Path.Combine(addOn.Folder, name)), name);
    }
}

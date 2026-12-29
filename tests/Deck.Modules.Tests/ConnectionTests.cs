using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using Deck.App.Platform;
using Deck.Core.GitHub;
using Deck.Core.Tests;
using Deck.Modules.RemoteAccess;

namespace Deck.Modules.Tests;

public sealed class ConnectionTests : IDisposable
{
    private const string Issues = "GET /repos/someone/pcs/issues?state=open&labels=deck-pc&per_page=100";
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly TempFolder temp = new();
    private readonly ManualClock clock = new() { Now = DateTimeOffset.UtcNow };
    private readonly FakeHttp http = new();
    private readonly List<FakePeer> peers = [];

    public ConnectionTests()
    {
        Directory.CreateDirectory(temp["shared"]);
        http.Answers[Issues] = (HttpStatusCode.OK, """[{"number":3,"title":"Home"},{"number":7,"title":"Work"}]""");
        http.Answers["DELETE /repos/someone/pcs/issues/comments/100"] = (HttpStatusCode.NoContent, "");
        http.Answers["DELETE /repos/someone/pcs/issues/comments/200"] = (HttpStatusCode.NoContent, "");
    }

    public void Dispose() => temp.Dispose();

    public sealed class FakePeer(string iceServers) : IPeer
    {
        public string IceServers { get; } = iceServers;
        public List<string> Calls { get; } = [];
        public TaskCompletionSource Open { get; } = new();
        public bool OpensAtOnce { get; init; } = true;
        public bool Disposed { get; private set; }

        public Task Opened => Open.Task;
        public event Action<string>? Received { add { } remove { } }
        public event Action? Closed;

        public Task<string> OfferAsync() { Calls.Add("offer"); return Task.FromResult("offer-sdp"); }
        public Task<string> AnswerAsync(string offer) { Calls.Add("answer " + offer); return Task.FromResult("answer-sdp"); }
        public Task AcceptAsync(string answer) { Calls.Add("accept " + answer); return Task.CompletedTask; }
        public Task SendAsync(string json) => Task.CompletedTask;
        public void Close() => Closed?.Invoke();
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }

    private Envelope Box(string passphrase = "correct horse") => new(passphrase, "someone/pcs", clock);

    private bool peersOpen = true;
    private Exception? peerProblem;

    private Connection Make(string name, string passphrase = "correct horse") =>
        new(new Mailbox(new HttpClient(http), "token", new RepositoryName("someone", "pcs")), Box(passphrase), name,
            ice =>
            {
                if (peerProblem is not null)
                    throw peerProblem;
                var peer = new FakePeer(ice);
                if (peersOpen)
                    peer.Open.SetResult();
                peers.Add(peer);
                return Task.FromResult<IPeer>(peer);
            },
            () => SharedFolders.Parse(temp["shared"]), () => false, new Log(temp["logs"]));

    private string Offer(string passphrase = "correct horse", int from = 3) =>
        Box(passphrase).Seal("offer", new JsonObject { ["from"] = from, ["name"] = "Home", ["iceServers"] = new JsonArray(), ["offer"] = "o" }.ToJsonString());

    private static string Comments(params (long Id, string Body)[] comments) =>
        new JsonArray([.. comments.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["body"] = c.Body })]).ToJsonString();

    [Fact]
    public async Task An_offer_from_the_other_PC_gets_an_answer_on_its_issue()
    {
        http.Answers["GET /repos/someone/pcs/issues/7/comments?per_page=100&page=1"] = (HttpStatusCode.OK, Comments((100, Offer())));
        http.Answers["POST /repos/someone/pcs/issues/3/comments"] = (HttpStatusCode.Created, """{"id":200}""");
        var work = Make("Work");

        await work.PollOnceAsync(None);

        var posted = http.Asked.Single(a => a.Request.Method == HttpMethod.Post && a.Request.RequestUri!.AbsolutePath.EndsWith("/3/comments", StringComparison.Ordinal));
        var letter = Box().Open((string)JsonNode.Parse(posted.Body)!["body"]!);
        Assert.Equal("answer", letter!.Kind);
        Assert.Equal("answer-sdp", (string)JsonNode.Parse(letter.Body)!["answer"]!);
        Assert.Equal(["answer o"], Assert.Single(peers).Calls);
        Assert.Equal("Home", work.ConnectedTo);
        Assert.Equal("Connected to Home", work.Status);
    }

    [Fact]
    public async Task Comments_are_deleted_once_the_channel_opens()
    {
        http.Answers["GET /repos/someone/pcs/issues/7/comments?per_page=100&page=1"] = (HttpStatusCode.OK, Comments((100, Offer())));
        http.Answers["POST /repos/someone/pcs/issues/3/comments"] = (HttpStatusCode.Created, """{"id":200}""");

        await Make("Work").PollOnceAsync(None);

        Assert.Equal(["/repos/someone/pcs/issues/comments/100", "/repos/someone/pcs/issues/comments/200"],
            http.Asked.Where(a => a.Request.Method == HttpMethod.Delete).Select(a => a.Request.RequestUri!.AbsolutePath).Order());
    }

    [Fact]
    public async Task A_letter_with_the_wrong_passphrase_is_ignored()
    {
        http.Answers["GET /repos/someone/pcs/issues/7/comments?per_page=100&page=1"] = (HttpStatusCode.OK, Comments((100, Offer("guessed"))));

        await Make("Work").PollOnceAsync(None);

        Assert.Empty(peers);
        Assert.DoesNotContain(http.Asked, a => a.Request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task A_second_offer_while_connected_is_ignored()
    {
        http.Answers["GET /repos/someone/pcs/issues/7/comments?per_page=100&page=1"] = (HttpStatusCode.OK, Comments((100, Offer())));
        http.Answers["POST /repos/someone/pcs/issues/3/comments"] = (HttpStatusCode.Created, """{"id":200}""");
        var work = Make("Work");
        await work.PollOnceAsync(None);

        http.Answers["GET /repos/someone/pcs/issues/7/comments?per_page=100&page=1"] = (HttpStatusCode.OK, Comments((101, Offer(from: 4))));
        await work.PollOnceAsync(None);

        Assert.Single(peers);
        Assert.Equal("Home", work.ConnectedTo);
    }

    [Fact]
    public async Task When_the_link_closes_it_waits_again()
    {
        http.Answers["GET /repos/someone/pcs/issues/7/comments?per_page=100&page=1"] = (HttpStatusCode.OK, Comments((100, Offer())));
        http.Answers["POST /repos/someone/pcs/issues/3/comments"] = (HttpStatusCode.Created, """{"id":200}""");
        var work = Make("Work");
        await work.PollOnceAsync(None);

        peers[0].Close();

        Assert.Null(work.ConnectedTo);
        Assert.Equal("Waiting for connections", work.Status);
        Assert.True(peers[0].Disposed);
    }

    [Fact]
    public async Task Connecting_posts_an_offer_with_the_relay_and_uses_the_answer()
    {
        var ice = IceServers.For("turn:relay.example.com:3478", "u", "p");
        http.Answers["GET /repos/someone/pcs/issues/3/comments?per_page=100&page=1"] = (HttpStatusCode.OK, "[]");
        http.OnRequest = (key, body) =>
        {
            if (key != "POST /repos/someone/pcs/issues/7/comments")
                return;
            var offer = JsonNode.Parse(Box().Open((string)JsonNode.Parse(body)!["body"]!)!.Body)!;
            Assert.Equal("turn:relay.example.com:3478", (string)offer["iceServers"]![1]!["urls"]![0]!);
            Assert.Equal(3, (int)offer["from"]!);
            var answer = Box().Seal("answer", new JsonObject { ["answer"] = "a", ["ref"] = (string)offer["ref"]! }.ToJsonString());
            http.Answers["GET /repos/someone/pcs/issues/3/comments?per_page=100&page=1"] = (HttpStatusCode.OK, Comments((200, answer)));
        };
        http.Answers["POST /repos/someone/pcs/issues/7/comments"] = (HttpStatusCode.Created, """{"id":100}""");

        await using var link = await Make("Home").ConnectAsync(7, ice, None);

        Assert.NotNull(link.Files);
        Assert.Equal(["offer", "accept a"], Assert.Single(peers).Calls);
        Assert.Equal(ice, peers[0].IceServers);
        Assert.Equal(2, http.Asked.Count(a => a.Request.Method == HttpMethod.Delete));
    }

    [Fact]
    public async Task An_answer_meant_for_another_offer_is_ignored()
    {
        var stale = Box().Seal("answer", new JsonObject { ["answer"] = "old", ["ref"] = "not-this-one" }.ToJsonString());
        http.Answers["GET /repos/someone/pcs/issues/3/comments?per_page=100&page=1"] = (HttpStatusCode.OK, Comments((200, stale)));
        http.Answers["POST /repos/someone/pcs/issues/7/comments"] = (HttpStatusCode.Created, """{"id":100}""");
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Make("Home").ConnectAsync(7, "[]", cancel.Token));

        Assert.DoesNotContain("accept old", Assert.Single(peers).Calls);
        Assert.True(peers[0].Disposed);
    }

    [Fact]
    public async Task A_GitHub_timeout_shows_in_status_and_polling_goes_on()
    {
        http.Throw = new TaskCanceledException("timeout");
        var work = Make("Work");

        await work.PollOnceAsync(None);
        Assert.Equal("GitHub took too long to answer. Deck tries again shortly.", work.Status);

        await work.PollOnceAsync(None);
        Assert.Equal(2, http.Asked.Count);
    }

    [Fact]
    public async Task A_browser_that_cannot_start_shows_in_status_and_polling_goes_on()
    {
        http.Answers["GET /repos/someone/pcs/issues/7/comments?per_page=100&page=1"] = (HttpStatusCode.OK, Comments((100, Offer())));
        peerProblem = new InvalidOperationException("WebView2 is missing");
        var work = Make("Work");

        await work.PollOnceAsync(None);

        Assert.Equal("Home could not be answered: WebView2 is missing", work.Status);
        Assert.Null(work.ConnectedTo);
    }

    [Fact]
    public async Task Stopping_while_an_answer_waits_closes_its_link()
    {
        http.Answers["GET /repos/someone/pcs/issues/7/comments?per_page=100&page=1"] = (HttpStatusCode.OK, Comments((100, Offer())));
        http.Answers["POST /repos/someone/pcs/issues/3/comments"] = (HttpStatusCode.Created, """{"id":200}""");
        peersOpen = false;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Make("Work").PollOnceAsync(stop.Token));

        Assert.True(Assert.Single(peers).Disposed);
    }

    [Fact]
    public async Task A_GitHub_refusal_shows_in_status_and_polling_goes_on()
    {
        http.Answers[Issues] = (HttpStatusCode.Unauthorized, "{}");
        var work = Make("Work");

        await work.PollOnceAsync(None);
        Assert.Equal("GitHub did not accept the token. Check the GitHub token in Remote access settings.", work.Status);

        await work.PollOnceAsync(None);
        Assert.Equal(2, http.Asked.Count);
    }
}

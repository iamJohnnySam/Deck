using System.Net;
using Deck.Core.GitHub;

namespace Deck.Core.Tests.GitHub;

public sealed class DeviceFlowTests
{
    private sealed class Server : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public Queue<Func<HttpResponseMessage>> Answers { get; } = [];
        public void Say(string json) => Answers.Enqueue(() => new(HttpStatusCode.OK) { Content = new StringContent(json) { Headers = { ContentType = new("application/json") } } });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Contains("application/json", request.Headers.Accept.ToString());
            Requests.Add($"{request.Method} {request.RequestUri} {await request.Content!.ReadAsStringAsync(ct)}");
            return Answers.Dequeue()();
        }
    }

    private readonly Server server = new();
    private readonly ManualClock clock = new();
    private readonly List<TimeSpan> waits = [];
    private DeviceFlow Flow => new(new HttpClient(server), "client", clock, (time, _) =>
    {
        waits.Add(time);
        clock.Now += time;
        return Task.CompletedTask;
    });

    private DeviceCode Code => new("ABCD-1234", "device-secret", TimeSpan.FromSeconds(5), clock.Now.AddMinutes(15));

    [Fact]
    public async Task Start_gives_the_code_to_type()
    {
        server.Say("""{ "device_code": "device-secret", "user_code": "ABCD-1234", "verification_uri": "https://github.com/login/device", "expires_in": 900, "interval": 7 }""");
        var code = await Flow.StartAsync(TestContext.Current.CancellationToken);
        Assert.Equal(new("ABCD-1234", "device-secret", TimeSpan.FromSeconds(7), clock.Now.AddSeconds(900)), code);
        Assert.Equal(["POST https://github.com/login/device/code client_id=client"], server.Requests);
    }

    [Fact]
    public async Task Waiting_asks_at_the_pace_that_GitHub_sets()
    {
        server.Say("""{ "error": "authorization_pending" }""");
        server.Say("""{ "error": "slow_down", "interval": 12 }""");
        server.Say("""{ "access_token": "ghu_a", "expires_in": 28800, "refresh_token": "ghr_b", "refresh_token_expires_in": 15897600, "token_type": "bearer" }""");
        var token = await Flow.WaitAsync(Code, TestContext.Current.CancellationToken);
        Assert.Equal(new("ghu_a", clock.Now.AddHours(8), "ghr_b"), token);
        Assert.Equal([5, 5, 12], waits.Select(w => w.TotalSeconds));
        Assert.Equal("POST https://github.com/login/oauth/access_token client_id=client&device_code=device-secret&grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code", server.Requests[0]);
    }

    [Fact]
    public async Task Token_that_does_not_expire_has_no_end()
    {
        server.Say("""{ "access_token": "ghu_a", "token_type": "bearer" }""");
        Assert.Equal(new("ghu_a"), await Flow.WaitAsync(Code, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Waiting_goes_on_when_the_network_drops_for_a_moment()
    {
        server.Answers.Enqueue(() => throw new HttpRequestException());
        server.Answers.Enqueue(() => new(HttpStatusCode.BadGateway));
        server.Say("""{ "access_token": "ghu_a" }""");
        Assert.Equal("ghu_a", (await Flow.WaitAsync(Code, TestContext.Current.CancellationToken)).Access);
    }

    [Theory]
    [InlineData("expired_token", "The code was not used in time.")]
    [InlineData("access_denied", "The sign-in was cancelled on GitHub.")]
    [InlineData("device_flow_disabled", "GitHub does not accept this sign-in (device_flow_disabled).")]
    public async Task Refusal_is_explained(string error, string message)
    {
        server.Say($$"""{ "error": "{{error}}" }""");
        var problem = await Assert.ThrowsAsync<GitHubException>(() => Flow.WaitAsync(Code, TestContext.Current.CancellationToken));
        Assert.Equal((GitHubProblem.SignIn, message), (problem.Problem, problem.Message));
    }

    [Fact]
    public async Task Waiting_ends_with_the_code()
    {
        for (var i = 0; i < 200; i++)
            server.Say("""{ "error": "authorization_pending" }""");
        var problem = await Assert.ThrowsAsync<GitHubException>(() => Flow.WaitAsync(Code, TestContext.Current.CancellationToken));
        Assert.Equal("The code was not used in time.", problem.Message);
        Assert.InRange(server.Requests.Count, 170, 180);
    }

    [Fact]
    public async Task Renewing_sends_the_refresh_token()
    {
        server.Say("""{ "access_token": "ghu_c", "expires_in": 28800, "refresh_token": "ghr_d" }""");
        Assert.Equal(new("ghu_c", clock.Now.AddHours(8), "ghr_d"), await Flow.RenewAsync("ghr_b", TestContext.Current.CancellationToken));
        Assert.Equal(["POST https://github.com/login/oauth/access_token client_id=client&grant_type=refresh_token&refresh_token=ghr_b"], server.Requests);
    }

    [Fact]
    public async Task Renewing_tells_a_used_up_token_from_a_lost_network()
    {
        server.Say("""{ "error": "bad_refresh_token" }""");
        Assert.Equal(GitHubProblem.SignIn, (await Assert.ThrowsAsync<GitHubException>(() => Flow.RenewAsync("x", TestContext.Current.CancellationToken))).Problem);
        server.Answers.Enqueue(() => throw new HttpRequestException());
        Assert.Equal(GitHubProblem.Offline, (await Assert.ThrowsAsync<GitHubException>(() => Flow.RenewAsync("x", TestContext.Current.CancellationToken))).Problem);
        server.Answers.Enqueue(() => new(HttpStatusCode.OK) { Content = new StringContent("<html>Sign in to this hotel</html>") });
        Assert.Equal(GitHubProblem.Offline, (await Assert.ThrowsAsync<GitHubException>(() => Flow.RenewAsync("x", TestContext.Current.CancellationToken))).Problem);
    }
}

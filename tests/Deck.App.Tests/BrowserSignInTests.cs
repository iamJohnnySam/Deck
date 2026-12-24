using System.Net;
using System.Net.Http;
using Deck.App.Notes;
using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.GitHub;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class BrowserSignInTests : IDisposable
{
    private sealed class Server : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public Func<string, string> Answer { get; set; } = _ => "{}";
        public TaskCompletionSource? Hold { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            Requests.Add(body);
            if (Hold is { } hold)
                await hold.Task.WaitAsync(ct);
            return new(HttpStatusCode.OK) { Content = new StringContent(Answer(body)) { Headers = { ContentType = new("application/json") } } };
        }
    }

    private readonly TempFolder folder = new();
    private readonly ManualClock clock = new();
    private readonly Server server = new();
    private readonly FakeSecrets secrets = new();
    private readonly AppSettings settings;
    private readonly DeviceFlow flow;
    private readonly GitHubSignIn signIn;
    private readonly List<string> events = [];
    private readonly List<string> opened = [];
    private int renewals;

    public BrowserSignInTests()
    {
        settings = new(new("notes", "Notes", AppKind.BuiltIn, "", [], GitHubSignIn.Definitions(withBrowser: true)),
            new JsonFileStore(folder["data"], clock), new JsonFileStore(folder["local"], clock), secrets);
        flow = new(new HttpClient(server), "client", clock, (_, _) => Task.CompletedTask);
        signIn = NewSignIn();
        signIn.Changed += () => events.Add("changed");
        signIn.BrowserAsked += () => events.Add("asked");
    }

    public void Dispose() => folder.Dispose();

    private static CancellationToken Now => TestContext.Current.CancellationToken;
    private GitHubSignIn NewSignIn() => new(settings, _ => Task.FromResult<string?>("cli"), new BrowserSignIn(flow, secrets, clock));
    private GitHubToken Token(string name = "first") => new($"access-{name}", clock.Now.AddHours(8), $"refresh-{name}");
    private void Choose(string mode) => Assert.True(settings.TrySet("signIn", SettingDefinition.Json(mode), out _));
    private void Renew() => server.Answer = _ => $$"""{ "access_token": "access-{{++renewals}}", "expires_in": 28800, "refresh_token": "refresh-{{renewals}}" }""";

    [Fact]
    public void Browser_is_offered_only_when_the_build_has_an_app()
    {
        Assert.Contains("Browser", GitHubSignIn.Definitions(true).First(s => s.Key == "signIn").Choices!);
        Assert.DoesNotContain("Browser", GitHubSignIn.Definitions(false).First(s => s.Key == "signIn").Choices!);
    }

    [Fact]
    public async Task Choosing_browser_asks_for_the_sign_in_and_signing_in_uses_it()
    {
        Choose("Browser");
        Assert.Contains("asked", events);
        Assert.Equal(GitHubProblem.SignIn, (await Assert.ThrowsAsync<GitHubException>(() => signIn.TokenAsync(Now))).Problem);
        events.Clear();
        signIn.SignedIn(Token());
        Assert.Equal(["changed"], events);
        Assert.Equal("access-first", await signIn.TokenAsync(Now));
    }

    [Fact]
    public async Task Signing_in_from_a_note_also_chooses_browser()
    {
        signIn.SignedIn(Token());
        Assert.Equal("Browser", settings.Get<string>("signIn"));
        Assert.Equal(["changed"], events);
        Assert.Equal("access-first", await signIn.TokenAsync(Now));
    }

    [Fact]
    public async Task Sign_in_lasts_after_a_restart_and_is_in_no_file()
    {
        signIn.SignedIn(Token());
        Assert.Equal("access-first", await NewSignIn().TokenAsync(Now));
        foreach (var file in Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain("first", File.ReadAllText(file));
    }

    [Fact]
    public async Task Leaving_browser_deletes_its_token()
    {
        signIn.SignedIn(Token());
        Choose("None");
        Assert.Null(await signIn.TokenAsync(Now));
        events.Clear();
        Choose("Browser");
        Assert.Contains("asked", events);
    }

    [Fact]
    public async Task Old_token_is_renewed_once_for_everyone_who_asks()
    {
        signIn.SignedIn(Token());
        clock.Now += TimeSpan.FromHours(7.99);
        Renew();
        server.Hold = new();
        using var closedNote = new CancellationTokenSource();
        var first = signIn.TokenAsync(closedNote.Token);
        var second = signIn.TokenAsync(Now);
        // The refresh token works once, so a note that closes must not throw away the answer.
        closedNote.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        server.Hold.SetResult();
        Assert.Equal("access-1", await second);
        Assert.Equal(["client_id=client&grant_type=refresh_token&refresh_token=refresh-first"], server.Requests);
        Assert.Equal("access-1", await NewSignIn().TokenAsync(Now));
    }

    [Fact]
    public async Task Refused_token_is_renewed()
    {
        signIn.SignedIn(Token());
        await signIn.TokenAsync(Now);
        Renew();
        signIn.Forget();
        Assert.Equal("access-1", await signIn.TokenAsync(Now));
        Assert.Equal("access-1", await signIn.TokenAsync(Now));
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task Sign_in_that_ended_on_GitHub_must_be_made_again()
    {
        signIn.SignedIn(Token());
        clock.Now += TimeSpan.FromDays(300);
        server.Answer = _ => """{ "error": "bad_refresh_token" }""";
        Assert.Equal(GitHubProblem.SignIn, (await Assert.ThrowsAsync<GitHubException>(() => signIn.TokenAsync(Now))).Problem);
        await Assert.ThrowsAsync<GitHubException>(() => signIn.TokenAsync(Now));
        Assert.Single(server.Requests);
        Assert.False(signIn.HasBrowserToken);
    }

    [Fact]
    public async Task Renewal_without_network_keeps_the_sign_in()
    {
        signIn.SignedIn(Token());
        clock.Now += TimeSpan.FromDays(1);
        server.Answer = _ => "not GitHub";
        Assert.Equal(GitHubProblem.Offline, (await Assert.ThrowsAsync<GitHubException>(() => signIn.TokenAsync(Now))).Problem);
        Renew();
        Assert.Equal("access-1", await signIn.TokenAsync(Now));
    }

    [Fact]
    public async Task Signing_out_during_a_renewal_stays_signed_out()
    {
        signIn.SignedIn(Token());
        clock.Now += TimeSpan.FromDays(1);
        Renew();
        server.Hold = new();
        var asked = signIn.TokenAsync(Now);
        Choose("None");
        server.Hold.SetResult();
        await Assert.ThrowsAsync<GitHubException>(() => asked);
        Assert.False(NewSignIn().HasBrowserToken);
    }

    private GitHubSignInViewModel Window(string appName = "deck-app") => new(flow, signIn, appName, opened.Add, text => opened.Add($"copied {text}"));

    private void AnswerSignIn(string last) => server.Answer = body => body.Contains("device_code") ? last
        : """{ "device_code": "secret", "user_code": "ABCD-1234", "expires_in": 900, "interval": 5 }""";

    [Fact]
    public void Window_does_not_say_signed_in_once_GitHub_refused_the_token()
    {
        signIn.SignedIn(Token());
        using (var window = Window())
            Assert.True(window.IsDone);
        signIn.Forget();
        using var after = Window();
        Assert.False(after.IsDone);
    }

    [Fact]
    public async Task Window_shows_the_code_then_that_it_worked()
    {
        AnswerSignIn("""{ "access_token": "access-new" }""");
        using var window = Window();
        var hold = server.Hold = new();
        var running = window.StartAsync();
        Assert.False(window.IsWaiting);
        server.Hold = new();
        hold.SetResult();
        for (var i = 0; i < 200 && !window.IsWaiting; i++)
            await Task.Delay(5, Now);
        Assert.Equal("ABCD-1234", window.Code);
        window.CopyAndOpenCommand.Execute(null);
        Assert.Equal(["copied ABCD-1234", "https://github.com/login/device"], opened);

        server.Hold.SetResult();
        await running;
        Assert.True(window.IsDone);
        Assert.Equal("access-new", await signIn.TokenAsync(Now));
        window.ChooseRepositoriesCommand.Execute(null);
        Assert.Equal("https://github.com/apps/deck-app/installations/new", opened[^1]);
    }

    [Fact]
    public async Task Window_explains_a_refusal_and_offers_another_try()
    {
        AnswerSignIn("""{ "error": "access_denied" }""");
        using var window = Window();
        await window.StartAsync();
        Assert.True(window.CanTryAgain);
        Assert.Equal("The sign-in was cancelled on GitHub.", window.Message);
        Assert.False(signIn.HasBrowserToken);
    }

    [Fact]
    public async Task Closing_the_window_stops_the_sign_in()
    {
        AnswerSignIn("""{ "access_token": "access-new" }""");
        var window = Window();
        server.Hold = new();
        var running = window.StartAsync();
        window.Dispose();
        await running;
        Assert.False(signIn.HasBrowserToken);
    }
}

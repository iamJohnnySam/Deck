using System.Net;
using System.Net.Sockets;
using System.Text;
using Deck.Core.GitHub;
using Deck.Core.Notes;
using Deck.Core.Storage;

namespace Deck.Core.Tests.GitHub;

public sealed class FakeGitHub : HttpMessageHandler
{
    public List<(string Method, string Url, string? Authorization, string Body)> Requests { get; } = [];
    public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => Json("[]");

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static string Issue(int number, string title = "Broken", string extra = "") =>
        $$"""{ "number": {{number}}, "title": "{{title}}", "html_url": "https://github.com/o/r/issues/{{number}}", "labels": [{ "name": "bug", "color": "d73a4a" }]{{extra}} }""";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add((request.Method.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(),
            request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
        return Answer(request);
    }
}

public class GitHubClientTests
{
    private static readonly RepositoryName Repo = new("o", "r");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly FakeGitHub server = new();
    private readonly ManualClock clock = new();
    private string? token = "secret-token";
    private readonly GitHubClient client;

    public GitHubClientTests() => client = new(new HttpClient(server), _ => Task.FromResult<string?>(token), clock);

    [Theory]
    [InlineData("octo/cat")]
    [InlineData(" https://github.com/octo/cat ")]
    [InlineData("https://github.com/octo/cat.git")]
    [InlineData("github.com/octo/cat/issues/12?x=1#y")]
    [InlineData("git@github.com:octo/cat.git")]
    [InlineData("https://www.github.com/octo/cat/")]
    public void A_repository_can_be_given_in_any_usual_form(string text)
    {
        Assert.True(RepositoryName.TryParse(text, out var found));
        Assert.Equal("octo/cat", found!.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("octo")]
    [InlineData("a/b/c")]
    [InlineData("https://example.com/octo/cat")]
    [InlineData("https://github.com.example.com/octo/cat")]
    [InlineData("octo/..")]
    [InlineData("octo/c?t")]
    [InlineData("octo/c t")]
    public void Anything_else_is_not_a_repository(string? text) => Assert.False(RepositoryName.TryParse(text, out _));

    [Fact]
    public async Task Issues_are_listed_without_pull_requests()
    {
        server.Answer = _ => FakeGitHub.Json($"[{FakeGitHub.Issue(2)}, {FakeGitHub.Issue(3, "A change", ", \"pull_request\": {}")}, {FakeGitHub.Issue(1, "Old")}]");
        var list = await client.GetIssuesAsync(Repo, Ct);
        Assert.Equal([2, 1], list.Issues.Select(i => i.Number));
        Assert.Equal(new IssueLabel("bug", "d73a4a"), Assert.Single(list.Issues[0].Labels));
        Assert.Equal("https://github.com/o/r/issues/2", list.Issues[0].Url);
        Assert.Equal((false, clock.Now), (list.HasMore, list.Fetched));
        var request = Assert.Single(server.Requests);
        Assert.StartsWith("https://api.github.com/repos/o/r/issues?state=open&per_page=100", request.Url);
        Assert.Equal("Bearer secret-token", request.Authorization);
    }

    [Fact]
    public async Task Without_a_token_none_is_sent()
    {
        token = null;
        await client.GetIssuesAsync(Repo, Ct);
        Assert.Null(server.Requests.Single().Authorization);
    }

    [Fact]
    public async Task A_large_repository_is_read_in_a_few_pages_and_marked_as_longer()
    {
        server.Answer = _ => FakeGitHub.Json($"[{string.Join(',', Enumerable.Range(1, 100).Select(i => FakeGitHub.Issue(i)))}]");
        var list = await client.GetIssuesAsync(Repo, Ct);
        Assert.True(list.HasMore);
        Assert.Equal(3, server.Requests.Count);
        Assert.EndsWith("page=3", server.Requests[2].Url);
    }

    [Theory]
    [InlineData(401, GitHubProblem.SignIn)]
    [InlineData(403, GitHubProblem.NotAllowed)]
    [InlineData(404, GitHubProblem.NotFound)]
    [InlineData(410, GitHubProblem.NotAllowed)]
    [InlineData(429, GitHubProblem.TooMany)]
    [InlineData(500, GitHubProblem.Failed)]
    [InlineData(503, GitHubProblem.Failed)]
    public async Task Each_refusal_is_explained(int status, GitHubProblem expected)
    {
        server.Answer = _ => FakeGitHub.Json("""{ "message": "no" }""", (HttpStatusCode)status);
        var problem = await Assert.ThrowsAsync<GitHubException>(() => client.GetIssuesAsync(Repo, Ct));
        Assert.Equal(expected, problem.Problem);
        Assert.EndsWith(".", problem.Message);
        Assert.DoesNotContain("secret-token", problem.ToString());
    }

    [Fact]
    public async Task A_used_up_limit_says_when_to_try_again()
    {
        server.Answer = _ =>
        {
            var answer = FakeGitHub.Json("{}", HttpStatusCode.Forbidden);
            answer.Headers.Add("x-ratelimit-remaining", "0");
            answer.Headers.Add("x-ratelimit-reset", clock.Now.AddMinutes(20).ToUnixTimeSeconds().ToString());
            return answer;
        };
        var problem = await Assert.ThrowsAsync<GitHubException>(() => client.GetIssuesAsync(Repo, Ct));
        Assert.Equal((GitHubProblem.TooMany, clock.Now.AddMinutes(20)), (problem.Problem, problem.RetryAt));

        server.Answer = _ =>
        {
            var answer = FakeGitHub.Json("{}", HttpStatusCode.Forbidden);
            answer.Headers.Add("Retry-After", "60");
            return answer;
        };
        problem = await Assert.ThrowsAsync<GitHubException>(() => client.GetIssuesAsync(Repo, Ct));
        Assert.Equal((GitHubProblem.TooMany, clock.Now.AddMinutes(1)), (problem.Problem, problem.RetryAt));
    }

    [Fact]
    public async Task A_secondary_limit_without_a_time_is_still_a_limit()
    {
        server.Answer = _ => FakeGitHub.Json("""{ "message": "You have exceeded a secondary rate limit." }""", HttpStatusCode.Forbidden);
        var problem = await Assert.ThrowsAsync<GitHubException>(() => client.CreateIssueAsync(Repo, "x", "", [], Ct));
        Assert.Equal((GitHubProblem.TooMany, clock.Now.AddMinutes(1)), (problem.Problem, problem.RetryAt));
    }

    [Fact]
    public async Task An_unreadable_answer_to_a_send_is_unclear()
    {
        server.Answer = _ =>
        {
            var answer = FakeGitHub.Json("{}", HttpStatusCode.Created);
            answer.Content.Headers.ContentType!.CharSet = "nonsense";
            return answer;
        };
        Assert.Equal(GitHubProblem.Unclear, (await Assert.ThrowsAsync<GitHubException>(() => client.CreateIssueAsync(Repo, "x", "", [], Ct))).Problem);
    }

    [Fact]
    public async Task No_connection_is_offline_and_nonsense_is_a_failure()
    {
        server.Answer = _ => throw new HttpRequestException("no such host", new SocketException());
        Assert.Equal(GitHubProblem.Offline, (await Assert.ThrowsAsync<GitHubException>(() => client.GetIssuesAsync(Repo, Ct))).Problem);
        server.Answer = _ => throw new TaskCanceledException("timeout", new TimeoutException());
        Assert.Equal(GitHubProblem.Offline, (await Assert.ThrowsAsync<GitHubException>(() => client.GetIssuesAsync(Repo, Ct))).Problem);
        server.Answer = _ => FakeGitHub.Json("<html>Sign in to the airport wifi</html>");
        Assert.Equal(GitHubProblem.Failed, (await Assert.ThrowsAsync<GitHubException>(() => client.GetIssuesAsync(Repo, Ct))).Problem);
        server.Answer = _ => FakeGitHub.Json("{}");
        Assert.Equal(GitHubProblem.Failed, (await Assert.ThrowsAsync<GitHubException>(() => client.GetIssuesAsync(Repo, Ct))).Problem);
    }

    [Theory]
    [InlineData("https://api.github.com/repositories/7/issues", true)]
    [InlineData("/repositories/7/issues", true)]
    [InlineData("https://evil.example/issues", false)]
    [InlineData("http://api.github.com/issues", false)]
    public async Task A_renamed_repository_is_followed_but_the_token_goes_nowhere_else(string target, bool followed)
    {
        server.Answer = r =>
        {
            if (!r.RequestUri!.AbsolutePath.StartsWith("/repos/"))
                return FakeGitHub.Json($"[{FakeGitHub.Issue(5)}]");
            var answer = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
            answer.Headers.Location = new(target, UriKind.RelativeOrAbsolute);
            return answer;
        };
        if (followed)
        {
            Assert.Equal(5, (await client.GetIssuesAsync(Repo, Ct)).Issues.Single().Number);
            Assert.Equal("Bearer secret-token", server.Requests[1].Authorization);
        }
        else
        {
            await Assert.ThrowsAsync<GitHubException>(() => client.GetIssuesAsync(Repo, Ct));
            Assert.Single(server.Requests);
        }
    }

    [Fact]
    public async Task An_issue_is_added_with_its_labels()
    {
        server.Answer = _ => FakeGitHub.Json(FakeGitHub.Issue(9, "New"), HttpStatusCode.Created);
        var made = await client.CreateIssueAsync(Repo, " New ", "Line \"one\"\ntwo", ["bug"], Ct);
        Assert.Equal((9, "New"), (made.Number, made.Title));
        var request = Assert.Single(server.Requests);
        Assert.Equal(("POST", "https://api.github.com/repos/o/r/issues"), (request.Method, request.Url));
        Assert.Contains("\"title\":\"New\"", request.Body);
        Assert.Contains("\"labels\":[\"bug\"]", request.Body);
    }

    [Fact]
    public async Task A_send_that_may_have_worked_is_never_called_a_failure()
    {
        server.Answer = _ => throw new TaskCanceledException("timeout", new TimeoutException());
        Assert.Equal(GitHubProblem.Unclear, (await Assert.ThrowsAsync<GitHubException>(() => client.CreateIssueAsync(Repo, "x", "", [], Ct))).Problem);
        server.Answer = _ => throw new HttpRequestException(HttpRequestError.ResponseEnded);
        Assert.Equal(GitHubProblem.Unclear, (await Assert.ThrowsAsync<GitHubException>(() => client.CreateIssueAsync(Repo, "x", "", [], Ct))).Problem);
        server.Answer = _ => FakeGitHub.Json("", HttpStatusCode.BadGateway);
        Assert.Equal(GitHubProblem.Unclear, (await Assert.ThrowsAsync<GitHubException>(() => client.CreateIssueAsync(Repo, "x", "", [], Ct))).Problem);
        server.Answer = _ => throw new HttpRequestException(HttpRequestError.NameResolutionError);
        Assert.Equal(GitHubProblem.Offline, (await Assert.ThrowsAsync<GitHubException>(() => client.CreateIssueAsync(Repo, "x", "", [], Ct))).Problem);
        server.Answer = _ => FakeGitHub.Json("""{ "message": "Validation Failed" }""", HttpStatusCode.UnprocessableEntity);
        Assert.Equal(GitHubProblem.Refused, (await Assert.ThrowsAsync<GitHubException>(() => client.CreateIssueAsync(Repo, "x", "", [], Ct))).Problem);
    }

    [Fact]
    public async Task Adding_needs_a_sign_in()
    {
        token = null;
        Assert.Equal(GitHubProblem.SignIn, (await Assert.ThrowsAsync<GitHubException>(() => client.CreateIssueAsync(Repo, "x", "", [], Ct))).Problem);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Labels_are_listed()
    {
        server.Answer = _ => FakeGitHub.Json("""[{ "name": "bug", "color": "d73a4a" }, { "name": "idea", "color": null }]""");
        Assert.Equal([new("bug", "d73a4a"), new("idea", "")], await client.GetLabelsAsync(Repo, Ct));
    }
}

public sealed class GitHubNoteTests : IDisposable
{
    private readonly TempFolder folder = new();
    public void Dispose() => folder.Dispose();

    [Fact]
    public void The_repository_and_unsent_draft_are_saved_with_the_note()
    {
        var clock = new ManualClock();
        var files = new JsonFileStore(folder.Path, clock);
        var sync = new SaveFolderSync(folder.Path, folder["baseline"], clock, files);
        var store = new NoteStore(files, sync, folder.Path, clock);
        var id = store.Create(NoteKind.GitHub, "Grey").Id;
        Assert.True(store.Find(id)!.IsEmpty);
        store.Update(id, n => n with { Repository = "o/r", Draft = new() { Title = "Idea", Body = "More", Labels = ["bug"] } });
        store.Flush();
        var note = new NoteStore(files, sync, folder.Path, clock).Find(id)!;
        Assert.Equal(("o/r", "Idea", "More", "bug"), (note.Repository, note.Draft!.Title, note.Draft.Body, note.Draft.Labels.Single()));
        Assert.False(note.IsEmpty);
        Assert.Equal("o/r", note.Name);
        Assert.Single(NoteStore.Search([note], "idea"));
        Assert.Single(NoteStore.Search([note], "o/r"));
    }
}

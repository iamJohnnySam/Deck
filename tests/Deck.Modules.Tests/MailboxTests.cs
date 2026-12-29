using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using Deck.Core.GitHub;
using Deck.Modules.RemoteAccess;

namespace Deck.Modules.Tests;

/// <summary>Answers requests from a table of "METHOD path" to status and body, and keeps what was asked.</summary>
public sealed class FakeHttp : HttpMessageHandler
{
    public Dictionary<string, (HttpStatusCode Status, string Body)> Answers { get; } = [];
    public List<(HttpRequestMessage Request, string Body)> Asked { get; } = [];
    public bool Offline { get; set; }
    public Exception? Throw { get; set; }
    public Dictionary<string, (string Name, string Value)> Headers { get; } = [];

    /// <summary>Called with "METHOD path" and the body before each answer is looked up, so a test can change the answers.</summary>
    public Action<string, string>? OnRequest { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Asked.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
        if (Offline)
            throw new HttpRequestException("offline");
        if (Throw is not null)
            throw Throw;
        var key = $"{request.Method} {request.RequestUri!.PathAndQuery}";
        OnRequest?.Invoke(key, Asked[^1].Body);
        var (status, body) = Answers.TryGetValue(key, out var answer) ? answer : (HttpStatusCode.NotFound, "{}");
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (Headers.TryGetValue(key, out var header))
            response.Headers.Add(header.Name, header.Value);
        return response;
    }
}

public class MailboxTests
{
    private const string Token = "github_pat_secret123";
    private const string Issues = "GET /repos/someone/pcs/issues?state=open&labels=deck-pc&per_page=100";
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly FakeHttp http = new();

    private Mailbox Box() => new(new HttpClient(http), Token, new RepositoryName("someone", "pcs"));

    [Fact]
    public async Task Own_issue_is_found_by_title_and_label()
    {
        http.Answers[Issues] = (HttpStatusCode.OK, """[{"number":3,"title":"Home"},{"number":7,"title":"Work"}]""");

        Assert.Equal(7, await Box().OwnIssueAsync("Work", None));
        Assert.DoesNotContain(http.Asked, a => a.Request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Own_issue_is_made_when_missing()
    {
        http.Answers[Issues] = (HttpStatusCode.OK, "[]");
        http.Answers["POST /repos/someone/pcs/labels"] = (HttpStatusCode.UnprocessableEntity, "{}");
        http.Answers["POST /repos/someone/pcs/issues"] = (HttpStatusCode.Created, """{"number":9}""");

        Assert.Equal(9, await Box().OwnIssueAsync("Work", None));
        var made = JsonNode.Parse(http.Asked.Single(a => a.Request.RequestUri!.AbsolutePath.EndsWith("/issues", StringComparison.Ordinal) && a.Request.Method == HttpMethod.Post).Body)!;
        Assert.Equal("Work", (string)made["title"]!);
        Assert.Equal("deck-pc", (string)made["labels"]![0]!);
    }

    [Fact]
    public async Task Pcs_leave_out_pull_requests()
    {
        http.Answers[Issues] = (HttpStatusCode.OK, """[{"number":3,"title":"Home"},{"number":4,"title":"A change","pull_request":{}}]""");

        Assert.Equal([(3, "Home")], await Box().PcsAsync(None));
    }

    [Fact]
    public async Task Read_returns_only_newer_comments_oldest_first()
    {
        http.Answers["GET /repos/someone/pcs/issues/3/comments?per_page=100&page=1"] =
            (HttpStatusCode.OK, """[{"id":10,"body":"old"},{"id":11,"body":"a"},{"id":12,"body":"b"}]""");

        Assert.Equal([(11L, "a"), (12L, "b")], await Box().ReadAsync(3, 10, None));
    }

    [Fact]
    public async Task Post_and_delete_go_to_the_comment()
    {
        http.Answers["POST /repos/someone/pcs/issues/3/comments"] = (HttpStatusCode.Created, """{"id":55}""");
        http.Answers["DELETE /repos/someone/pcs/issues/comments/55"] = (HttpStatusCode.NoContent, "");

        Assert.Equal(55, await Box().PostAsync(3, "deck1:xyz", None));
        await Box().DeleteAsync(55, None);

        Assert.Equal("deck1:xyz", (string)JsonNode.Parse(http.Asked[0].Body)!["body"]!);
        Assert.Equal(HttpMethod.Delete, http.Asked[1].Request.Method);
    }

    [Fact]
    public async Task Requests_carry_the_token_and_api_version()
    {
        http.Answers[Issues] = (HttpStatusCode.OK, "[]");

        await Box().PcsAsync(None);

        var request = http.Asked.Single().Request;
        Assert.Equal("Bearer " + Token, request.Headers.Authorization!.ToString());
        Assert.Equal("2022-11-28", request.Headers.GetValues("X-GitHub-Api-Version").Single());
        Assert.Contains("application/vnd.github+json", request.Headers.Accept.ToString());
        Assert.NotEmpty(request.Headers.UserAgent);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "GitHub did not accept the token. Check the GitHub token in Remote access settings.")]
    [InlineData(HttpStatusCode.NotFound, "GitHub cannot find the repository, or the token cannot see it.")]
    [InlineData(HttpStatusCode.Forbidden, "The GitHub token cannot write issues in that repository. Give it Issues: Read and write.")]
    [InlineData(HttpStatusCode.TooManyRequests, "GitHub asks Deck to wait. It tries again shortly.")]
    public async Task GitHub_refusals_say_what_to_check(HttpStatusCode status, string message)
    {
        http.Answers[Issues] = (status, """{"message":"github_pat_secret123 is bad"}""");

        var problem = await Assert.ThrowsAsync<RemoteException>(() => Box().PcsAsync(None));

        Assert.Equal(message, problem.Message);
        Assert.DoesNotContain(Token, problem.Message);
    }

    [Theory]
    [InlineData("X-RateLimit-Remaining", "0")]
    [InlineData("Retry-After", "60")]
    public async Task A_403_that_is_a_rate_limit_asks_to_wait(string header, string value)
    {
        http.Answers[Issues] = (HttpStatusCode.Forbidden, "{}");
        http.Headers[Issues] = (header, value);

        Assert.Equal("GitHub asks Deck to wait. It tries again shortly.", (await Assert.ThrowsAsync<RemoteException>(() => Box().PcsAsync(None))).Message);
    }

    [Fact]
    public async Task A_slow_GitHub_is_a_problem_to_show_not_a_cancel()
    {
        http.Throw = new TaskCanceledException("timeout");

        Assert.Equal("GitHub took too long to answer. Deck tries again shortly.", (await Assert.ThrowsAsync<RemoteException>(() => Box().PcsAsync(None))).Message);
    }

    [Fact]
    public async Task An_answer_that_is_not_json_is_a_problem_to_show()
    {
        http.Answers[Issues] = (HttpStatusCode.OK, "<html>Sign in to the network</html>");

        Assert.Equal("GitHub's answer could not be read. Deck tries again shortly.", (await Assert.ThrowsAsync<RemoteException>(() => Box().PcsAsync(None))).Message);
    }

    [Fact]
    public async Task Without_a_network_it_says_so()
    {
        http.Offline = true;

        Assert.Equal("Cannot reach GitHub. Check this PC's internet connection.", (await Assert.ThrowsAsync<RemoteException>(() => Box().PcsAsync(None))).Message);
    }
}

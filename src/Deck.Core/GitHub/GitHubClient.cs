using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Deck.Core.GitHub;

public sealed record IssueLabel(string Name, string Colour);

public sealed record Issue(int Number, string Title, string Url, List<IssueLabel> Labels);

/// <summary>A repository's open issues as they were at one moment, newest first.</summary>
public sealed record IssueList
{
    public List<Issue> Issues { get; init => field = value ?? []; } = [];
    public bool HasMore { get; init; }
    public DateTimeOffset? Fetched { get; init; }
}

public enum GitHubProblem { Offline, SignIn, NotFound, NotAllowed, TooMany, Refused, Unclear, Failed }

/// <summary>Something went wrong with GitHub. The message is for the user and never holds a token.</summary>
public sealed class GitHubException(GitHubProblem problem, string message, DateTimeOffset? retryAt = null) : Exception(message)
{
    public GitHubProblem Problem => problem;
    public DateTimeOffset? RetryAt => retryAt;
}

/// <summary>
/// The few things Deck asks of GitHub. The HttpClient must not follow redirects by itself:
/// they are followed here, and only within api.github.com, so the token cannot go anywhere else.
/// </summary>
public sealed class GitHubClient(HttpClient http, Func<CancellationToken, Task<string?>> token, TimeProvider clock)
{
    private const int PageSize = 100;
    private const int MaxPages = 3;
    private const int MaxRedirects = 3;
    private static readonly Uri Home = new("https://api.github.com/");

    private sealed record IssueData(int Number, string? Title, string? Html_url, List<LabelData>? Labels, JsonElement? Pull_request)
    {
        public Issue ToIssue() => new(Number, Title ?? "", Html_url ?? "", [.. (Labels ?? []).Select(l => l.ToLabel())]);
    }

    private sealed record LabelData(string? Name, string? Color)
    {
        public IssueLabel ToLabel() => new(Name ?? "", Color ?? "");
    }

    private sealed record ErrorData(string? Message);

    public async Task<IssueList> GetIssuesAsync(RepositoryName repository, CancellationToken ct = default)
    {
        List<Issue> issues = [];
        var more = true;
        for (var page = 1; more && page <= MaxPages; page++)
        {
            var found = await GetAsync<List<IssueData>>($"repos/{repository}/issues?state=open&per_page={PageSize}&page={page}", ct).ConfigureAwait(false);
            // GitHub counts pull requests as issues.
            issues.AddRange(found.Where(i => i.Pull_request is null).Select(i => i.ToIssue()));
            more = found.Count == PageSize;
        }

        // An issue added while the pages were read can move another onto the next page.
        return new() { Issues = [.. issues.DistinctBy(i => i.Number)], HasMore = more, Fetched = clock.GetUtcNow() };
    }

    public async Task<IReadOnlyList<IssueLabel>> GetLabelsAsync(RepositoryName repository, CancellationToken ct = default) =>
        [.. (await GetAsync<List<LabelData>>($"repos/{repository}/labels?per_page={PageSize}", ct).ConfigureAwait(false)).Select(l => l.ToLabel())];

    /// <summary>Adds an issue. <see cref="GitHubProblem.Unclear"/> means it may have been added all the same.</summary>
    public async Task<Issue> CreateIssueAsync(RepositoryName repository, string title, string body, IReadOnlyList<string> labels, CancellationToken ct = default)
    {
        if (await token(ct).ConfigureAwait(false) is null)
            throw new GitHubException(GitHubProblem.SignIn, "Sign in to GitHub in the settings for sticky notes to add an issue.");
        using var answer = await SendAsync(HttpMethod.Post, $"repos/{repository}/issues", new { title = title.Trim(), body, labels }, ct).ConfigureAwait(false);
        try
        {
            return (await ReadAsync<IssueData>(answer, ct).ConfigureAwait(false)).ToIssue();
        }
        catch (GitHubException)
        {
            throw Unclear();
        }
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        using var answer = await SendAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false);
        return await ReadAsync<T>(answer, ct).ConfigureAwait(false);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage answer, CancellationToken ct)
    {
        try
        {
            if (await answer.Content.ReadFromJsonAsync<T>(ct).ConfigureAwait(false) is { } value)
                return value;
        }
        catch (Exception e) when (IsUnreadable(e, ct))
        {
        }

        throw new GitHubException(GitHubProblem.Failed, "The answer was not from GitHub. A sign-in page on this network may be in the way.");
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? content, CancellationToken ct)
    {
        var secret = await token(ct).ConfigureAwait(false);
        var address = new Uri(Home, path);
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(method, address);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.UserAgent.ParseAdd("Deck");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            if (secret is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            if (content is not null)
                request.Content = JsonContent.Create(content);

            HttpResponseMessage answer;
            try
            {
                answer = await http.SendAsync(request, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                var neverSent = e is HttpRequestException
                {
                    HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
                        or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError
                };
                throw method == HttpMethod.Get || neverSent
                    ? new GitHubException(GitHubProblem.Offline, "GitHub could not be reached.")
                    : Unclear();
            }

            if (answer.IsSuccessStatusCode)
                return answer;

            using (answer)
            {
                if ((int)answer.StatusCode is 301 or 302 or 307 or 308 && answer.Headers.Location is { } location && hop < MaxRedirects)
                {
                    var next = new Uri(address, location);
                    if (next.Scheme == Home.Scheme && next.Authority == Home.Authority)
                    {
                        address = next;
                        continue;
                    }
                }

                throw await ExplainAsync(answer, method, secret is not null, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task<GitHubException> ExplainAsync(HttpResponseMessage answer, HttpMethod method, bool isSignedIn, CancellationToken ct)
    {
        var message = await MessageAsync(answer, ct).ConfigureAwait(false);
        if (RetryAt(answer, message) is { } retryAt)
        {
            return new(GitHubProblem.TooMany, isSignedIn
                ? "GitHub has had too many requests for now."
                : "GitHub allows few requests without a sign-in. Sign in, in the settings for sticky notes, to allow more.", retryAt);
        }

        switch (answer.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                return new(GitHubProblem.SignIn, "GitHub did not accept the sign-in. Sign in again in the settings for sticky notes.");
            case HttpStatusCode.Forbidden:
                return new(GitHubProblem.NotAllowed, method == HttpMethod.Get
                    ? "Your GitHub sign-in is not allowed to read these issues."
                    : "Your GitHub sign-in is not allowed to add issues here. A token needs the Issues permission, set to read and write.");
            case HttpStatusCode.NotFound:
                return new(GitHubProblem.NotFound, isSignedIn
                    ? "There is no such repository, or your GitHub sign-in cannot see it."
                    : "There is no such repository, or it is private. Sign in, in the settings for sticky notes, to see private ones.");
            case HttpStatusCode.Gone:
                return new(GitHubProblem.NotAllowed, "This repository has issues turned off.");
            case HttpStatusCode.UnprocessableEntity:
                return new(GitHubProblem.Refused, $"GitHub refused the issue: {message}.");
            case var status when (int)status >= 500 && method != HttpMethod.Get:
                return Unclear();
            default:
                return new(GitHubProblem.Failed, $"GitHub answered with an error ({(int)answer.StatusCode}).");
        }
    }

    private static GitHubException Unclear() =>
        new(GitHubProblem.Unclear, "GitHub did not confirm this, so the issue may or may not have been added. Look for it in the list before sending again.");

    private DateTimeOffset? RetryAt(HttpResponseMessage answer, string message)
    {
        if (answer.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests))
            return null;
        var now = clock.GetUtcNow();
        if (answer.Headers.RetryAfter is { } retry)
            return retry.Date ?? now + retry.Delta;
        if (Header("x-ratelimit-remaining") == "0" && long.TryParse(Header("x-ratelimit-reset"), CultureInfo.InvariantCulture, out var reset)
            && reset is > 0 and < 253402300800)
            return DateTimeOffset.FromUnixTimeSeconds(reset);
        return answer.StatusCode == HttpStatusCode.TooManyRequests || message.Contains("rate limit", StringComparison.OrdinalIgnoreCase) ? now.AddMinutes(1) : null;

        string? Header(string name) => answer.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
    }

    private static async Task<string> MessageAsync(HttpResponseMessage answer, CancellationToken ct)
    {
        try
        {
            return (await answer.Content.ReadFromJsonAsync<ErrorData>(ct).ConfigureAwait(false))?.Message?.TrimEnd('.') ?? "no reason given";
        }
        catch (Exception e) when (IsUnreadable(e, ct))
        {
            return "no reason given";
        }
    }

    // An unknown character set is an InvalidOperationException, and a time-out while reading a cancelled task.
    private static bool IsUnreadable(Exception e, CancellationToken ct) =>
        e is JsonException or HttpRequestException or IOException or NotSupportedException or InvalidOperationException
        || (e is OperationCanceledException && !ct.IsCancellationRequested);
}

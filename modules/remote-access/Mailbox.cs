using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Deck.Core.GitHub;

namespace Deck.Modules.RemoteAccess;

/// <summary>
/// The PCs find each other through a private GitHub repository: one open issue per PC, labelled deck-pc, and comments on a PC's
/// issue are the messages for it. The messages are sealed, so GitHub only ever holds text it cannot read.
/// </summary>
public sealed class Mailbox(HttpClient http, string token, RepositoryName repository)
{
    public const string Label = "deck-pc";

    private string Repo => $"https://api.github.com/repos/{repository.Owner}/{repository.Name}";

    public async Task<int> OwnIssueAsync(string name, CancellationToken ct)
    {
        foreach (var (issue, title) in await PcsAsync(ct))
        {
            if (title == name)
                return issue;
        }

        // Made already, or made by GitHub with the issue; either way the issue below gets it.
        await SendAsync(HttpMethod.Post, $"{Repo}/labels", new JsonObject { ["name"] = Label, ["color"] = "5319e7" }, ct, allow: HttpStatusCode.UnprocessableEntity);
        var made = await SendAsync(HttpMethod.Post, $"{Repo}/issues", new JsonObject
        {
            ["title"] = name,
            ["body"] = "Deck's remote access reaches this PC through the comments here. They are encrypted.",
            ["labels"] = new JsonArray(Label),
        }, ct);
        return (int)made!["number"]!;
    }

    public async Task<IReadOnlyList<(int Issue, string Name)>> PcsAsync(CancellationToken ct)
    {
        var issues = (await SendAsync(HttpMethod.Get, $"{Repo}/issues?state=open&labels={Label}&per_page=100", null, ct))!.AsArray();
        return [.. issues.Where(i => i!["pull_request"] is null).Select(i => ((int)i!["number"]!, (string?)i["title"] ?? ""))];
    }

    public async Task<long> PostAsync(int issue, string text, CancellationToken ct) =>
        (long)(await SendAsync(HttpMethod.Post, $"{Repo}/issues/{issue}/comments", new JsonObject { ["body"] = text }, ct))!["id"]!;

    /// <summary>The comments newer than <paramref name="after"/>, oldest first.</summary>
    public async Task<IReadOnlyList<(long Id, string Text)>> ReadAsync(int issue, long after, CancellationToken ct)
    {
        var found = new List<(long Id, string Text)>();
        for (var page = 1; ; page++)
        {
            var comments = (await SendAsync(HttpMethod.Get, $"{Repo}/issues/{issue}/comments?per_page=100&page={page}", null, ct))!.AsArray();
            found.AddRange(comments.Select(c => ((long)c!["id"]!, (string?)c["body"] ?? "")).Where(c => c.Item1 > after));
            if (comments.Count < 100)
                return found;
        }
    }

    public Task DeleteAsync(long comment, CancellationToken ct) =>
        SendAsync(HttpMethod.Delete, $"{Repo}/issues/comments/{comment}", null, ct, allow: HttpStatusCode.NotFound);

    private async Task<JsonNode?> SendAsync(HttpMethod method, string address, JsonObject? body, CancellationToken ct, HttpStatusCode? allow = null)
    {
        using var request = new HttpRequestMessage(method, address);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        request.Headers.UserAgent.ParseAdd("Deck");
        if (body is not null)
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (HttpRequestException)
        {
            throw new RemoteException("Cannot reach GitHub. Check this PC's internet connection.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new RemoteException("GitHub took too long to answer. Deck tries again shortly.");
        }

        using (response)
        {
            if (response.StatusCode == allow)
                return null;
            if (!response.IsSuccessStatusCode)
            {
                throw new RemoteException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "GitHub did not accept the token. Check the GitHub token in Remote access settings.",
                    HttpStatusCode.NotFound => "GitHub cannot find the repository, or the token cannot see it.",
                    HttpStatusCode.TooManyRequests => "GitHub asks Deck to wait. It tries again shortly.",
                    HttpStatusCode.Forbidden when response.Headers.RetryAfter is not null || (response.Headers.TryGetValues("X-RateLimit-Remaining", out var left) && left.Contains("0"))
                        => "GitHub asks Deck to wait. It tries again shortly.",
                    HttpStatusCode.Forbidden => "The GitHub token cannot write issues in that repository. Give it Issues: Read and write.",
                    _ => $"GitHub answered {(int)response.StatusCode}. Deck tries again shortly.",
                });
            }

            try
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                return text.Length == 0 ? null : JsonNode.Parse(text);
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or IOException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
            {
                throw new RemoteException("GitHub's answer could not be read. Deck tries again shortly.");
            }
        }
    }
}

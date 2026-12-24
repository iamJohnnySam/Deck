using System.Net.Http.Json;
using System.Text.Json;

namespace Deck.Core.GitHub;

/// <summary>What GitHub gives after a sign-in. The access token lasts some hours; the refresh token gets the next pair, and works once.</summary>
public sealed record GitHubToken(string Access, DateTimeOffset? AccessUntil = null, string? Refresh = null);

/// <summary>A sign-in that has started. The user types UserCode on GitHub's page, and Secret asks whether they have.</summary>
public sealed record DeviceCode(string UserCode, string Secret, TimeSpan Every, DateTimeOffset Until);

/// <summary>Signs in through the user's own browser, so that Deck never sees a password. Needs a GitHub App with device flow turned on.</summary>
/// <param name="clientId">The app's public id. No secret is needed.</param>
public sealed class DeviceFlow(HttpClient http, string clientId, TimeProvider clock, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    /// <summary>Where the user types the code. Fixed here, so that no answer from the network can send them elsewhere.</summary>
    public const string Page = "https://github.com/login/device";

    private const string TokenAddress = "https://github.com/login/oauth/access_token";
    private readonly Func<TimeSpan, CancellationToken, Task> delay = delay ?? Task.Delay;

    private sealed record Answer(
        string? Error, int? Interval, int? Expires_in,
        string? Device_code, string? User_code,
        string? Access_token, string? Refresh_token);

    public async Task<DeviceCode> StartAsync(CancellationToken ct = default)
    {
        var answer = await AskAsync("https://github.com/login/device/code", [], ct).ConfigureAwait(false);
        return answer is { Device_code: { } secret, User_code: { } code }
            ? new(code, secret, TimeSpan.FromSeconds(answer.Interval ?? 5), clock.GetUtcNow().AddSeconds(answer.Expires_in ?? 900))
            : throw Refused(answer.Error);
    }

    /// <summary>Waits until the user has typed the code.</summary>
    public async Task<GitHubToken> WaitAsync(DeviceCode code, CancellationToken ct = default)
    {
        var every = code.Every;
        while (true)
        {
            await delay(every, ct).ConfigureAwait(false);
            if (clock.GetUtcNow() > code.Until)
                throw Refused("expired_token");
            Answer answer;
            try
            {
                answer = await AskAsync(TokenAddress, [new("device_code", code.Secret), new("grant_type", "urn:ietf:params:oauth:grant-type:device_code")], ct).ConfigureAwait(false);
            }
            catch (GitHubException e) when (e.Problem == GitHubProblem.Offline)
            {
                // The network can drop while the user is in the browser.
                continue;
            }

            switch (answer.Error)
            {
                case "authorization_pending":
                    break;
                case "slow_down":
                    every = answer.Interval is { } seconds ? TimeSpan.FromSeconds(seconds) : every + TimeSpan.FromSeconds(5);
                    break;
                default:
                    return ToToken(answer);
            }
        }
    }

    /// <summary>Exchanges a refresh token for a new pair. <see cref="GitHubProblem.SignIn"/> means it no longer works.</summary>
    public async Task<GitHubToken> RenewAsync(string refresh, CancellationToken ct = default) =>
        ToToken(await AskAsync(TokenAddress, [new("grant_type", "refresh_token"), new("refresh_token", refresh)], ct).ConfigureAwait(false));

    private GitHubToken ToToken(Answer answer) => answer.Access_token is { Length: > 0 } access
        ? new(access, answer.Expires_in is { } seconds ? clock.GetUtcNow().AddSeconds(seconds) : null, answer.Refresh_token)
        : throw Refused(answer.Error);

    private static GitHubException Refused(string? error) => new(GitHubProblem.SignIn, error switch
    {
        "expired_token" => "The code was not used in time.",
        "access_denied" => "The sign-in was cancelled on GitHub.",
        "bad_refresh_token" => "The GitHub sign-in has ended. Sign in again.",
        _ => $"GitHub does not accept this sign-in ({error ?? "no reason given"}).",
    });

    private async Task<Answer> AskAsync(string address, List<KeyValuePair<string, string>> fields, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, address)
        {
            Content = new FormUrlEncodedContent([new("client_id", clientId), .. fields]),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("Deck");
        try
        {
            using var answer = await http.SendAsync(request, ct).ConfigureAwait(false);
            // GitHub gives its reasons with a good status, and some also with a bad one.
            if (await answer.Content.ReadFromJsonAsync<Answer>(ct).ConfigureAwait(false) is { } read && (answer.IsSuccessStatusCode || read.Error is not null))
                return read;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException or NotSupportedException or InvalidOperationException
            || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
        }

        throw new GitHubException(GitHubProblem.Offline, "GitHub could not be reached.");
    }
}

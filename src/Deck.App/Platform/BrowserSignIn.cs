using System.ComponentModel;
using System.Text.Json;
using Deck.Core.Apps;
using Deck.Core.GitHub;

namespace Deck.App.Platform;

/// <summary>Keeps the token from a sign-in with the browser, in Credential Manager only, and renews it before it ends.</summary>
public sealed class BrowserSignIn(DeviceFlow flow, ISecretStore secrets, TimeProvider clock)
{
    private const string App = "notes";
    private const string Key = "browser";
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(5);
    private readonly Lock gate = new();
    private GitHubToken? token = Read(secrets);
    private string? refused;
    private Task<string>? renewing;

    /// <summary>Whether there is a sign-in that GitHub has not refused.</summary>
    public bool HasToken
    {
        get
        {
            lock (gate)
                return token is not null && token.Access != refused;
        }
    }

    public Task<string> TokenAsync(CancellationToken ct)
    {
        lock (gate)
        {
            if (token is null)
                return Task.FromException<string>(NotSignedIn());
            if (token.Access != refused && !(token.AccessUntil - Margin <= clock.GetUtcNow()))
                return Task.FromResult(token.Access);
            // A refresh token works once. So everyone waits for one renewal, and nobody who leaves can stop it.
            if (renewing is null or { IsCompleted: true })
                renewing = RenewAsync(token);
            return renewing.WaitAsync(ct);
        }
    }

    public void Save(GitHubToken newToken)
    {
        lock (gate)
        {
            (token, refused) = (newToken, null);
            try
            {
                secrets.Set(App, Key, JsonSerializer.Serialize(newToken));
            }
            catch (Win32Exception)
            {
                // It still works until Deck closes.
            }
        }
    }

    public void Delete()
    {
        lock (gate)
        {
            (token, refused) = (null, null);
            try
            {
                secrets.Delete(App, Key);
            }
            catch (Win32Exception)
            {
            }
        }
    }

    /// <summary>GitHub did not accept the token, so the next one to ask gets a new one.</summary>
    public void Refused()
    {
        lock (gate)
            refused = token?.Access;
    }

    private async Task<string> RenewAsync(GitHubToken old)
    {
        GitHubToken renewed;
        try
        {
            renewed = old.Refresh is { } refresh ? await flow.RenewAsync(refresh).ConfigureAwait(false) : throw NotSignedIn();
        }
        catch (GitHubException e) when (e.Problem == GitHubProblem.SignIn)
        {
            lock (gate)
            {
                if (token == old)
                    Delete();
            }

            throw;
        }

        lock (gate)
        {
            // The user may have signed out, or in again, in the meantime.
            if (token != old)
                return token?.Access ?? throw NotSignedIn();
            Save(renewed);
            return renewed.Access;
        }
    }

    private static GitHubException NotSignedIn() => new(GitHubProblem.SignIn, "You are not signed in to GitHub.");

    private static GitHubToken? Read(ISecretStore secrets)
    {
        try
        {
            return secrets.Get(App, Key) is { } saved && JsonSerializer.Deserialize<GitHubToken>(saved) is { Access.Length: > 0 } read ? read : null;
        }
        catch (Exception e) when (e is Win32Exception or JsonException)
        {
            return null;
        }
    }
}

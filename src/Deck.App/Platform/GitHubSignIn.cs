using System.ComponentModel;
using System.Diagnostics;
using Deck.Core.Apps;
using Deck.Core.GitHub;

namespace Deck.App.Platform;

/// <summary>Where the GitHub token comes from. It is held in memory only, and never written anywhere by Deck but Credential Manager.</summary>
public sealed class GitHubSignIn
{
    private const string None = "None";
    private const string Cli = "GitHub CLI";
    private const string Pasted = "Token";

    private readonly AppSettings settings;
    private readonly Func<CancellationToken, Task<string?>> askCli;
    private string? fromCli;
    private (string Mode, string? Token) known;

    /// <param name="askCli">Gives the GitHub CLI's token, or null when it has none.</param>
    public GitHubSignIn(AppSettings settings, Func<CancellationToken, Task<string?>> askCli)
    {
        (this.settings, this.askCli) = (settings, askCli);
        known = Current();
        settings.Changed += OnSettingChanged;
    }

    public static IReadOnlyList<SettingDefinition> Settings { get; } =
    [
        new("refresh", "Refresh GitHub issues every (minutes)", SettingType.Number, SettingDefinition.Json(5), 1, 1440),
        new("signIn", "GitHub sign-in", SettingType.Choice, SettingDefinition.Json(None), Choices: [None, Cli, Pasted], Local: true),
        new("token", "GitHub token", SettingType.Secret, SettingDefinition.Json("")),
    ];

    public event Action? Changed;

    /// <summary>Null means no sign-in, which is enough to read public repositories.</summary>
    public async Task<string?> TokenAsync(CancellationToken ct)
    {
        switch (settings.Get<string>("signIn"))
        {
            case Cli:
                return fromCli ??= await askCli(ct).ConfigureAwait(false)
                    ?? throw new GitHubException(GitHubProblem.SignIn, "The GitHub CLI is not installed or not signed in. Run \"gh auth login\", or choose another sign-in in the settings for sticky notes.");
            case Pasted:
                return Saved() ?? throw new GitHubException(GitHubProblem.SignIn, "Paste a GitHub token in the settings for sticky notes.");
            default:
                return null;
        }
    }

    /// <summary>Call when GitHub refused the token, because the CLI may have a newer one.</summary>
    public void Forget() => fromCli = null;

    /// <summary>Asks the installed GitHub CLI for its token.</summary>
    public static async Task<string?> AskCliAsync(CancellationToken ct)
    {
        // Looked up here, because Windows would also start a gh.exe that happens to be in the current folder.
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified).Select(p => Path.Combine(p, "gh.exe")).FirstOrDefault(File.Exists);
        if (path is null)
            return null;

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path, "auth token --hostname github.com")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            try
            {
                var errors = process.StandardError.ReadToEndAsync(limit.Token);
                var output = await process.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false);
                await errors.ConfigureAwait(false);
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                return process.ExitCode == 0 ? Clean(output) : null;
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                ct.ThrowIfCancellationRequested();
                return null;
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private static string? Clean(string? token) => token?.Trim() is { Length: > 0 } text && text.All(c => c is > ' ' and < (char)127) ? text : null;

    private string? Saved()
    {
        try
        {
            return Clean(settings.GetSecret("token"));
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private void OnSettingChanged(string key)
    {
        if (key is not ("signIn" or "token"))
            return;
        var (before, now) = (known, Current());
        // The event also comes when nothing changed, such as after a sync.
        if (now == before)
            return;
        (known, fromCli) = (now, null);
        // Pasting a token means wanting to use it. This comes back here with the new mode.
        if (now.Token is not null && now.Token != before.Token && now.Mode != Pasted
            && settings.TrySet("signIn", SettingDefinition.Json(Pasted), out _))
            return;
        Changed?.Invoke();
    }

    private (string Mode, string? Token) Current() => (settings.Get<string>("signIn"), Saved());
}

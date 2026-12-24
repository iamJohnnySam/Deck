using System.Net;
using System.Net.Http;
using Deck.App.Platform;

namespace Deck.App.Updates;

public enum UpdateState { NotInstalled, Idle, Checking, Downloading, Ready, Failed }

/// <summary>
/// Decides when to look for a new version and when to put it in place: as Deck starts, as it closes, or when asked.
/// Never while Deck is in use, and never by itself when the user turned updates off. Lives on the UI thread.
/// </summary>
public sealed class UpdateService(IUpdateFeed feed, Func<bool> isOn, string triedFile, TimeProvider clock, Log log)
{
    private static readonly TimeSpan AfterStart = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Between = TimeSpan.FromDays(1);
    private static readonly TimeSpan AfterFailure = TimeSpan.FromHours(1);
    private DateTimeOffset nextAt = clock.GetUtcNow() + AfterStart;

    public UpdateState State { get; private set; } = !feed.IsInstalled ? UpdateState.NotInstalled : feed.Pending is null ? UpdateState.Idle : UpdateState.Ready;

    /// <summary>The version that is being downloaded, or waits.</summary>
    public string? Version { get; private set; } = feed.IsInstalled ? feed.Pending : null;

    public string? Problem { get; private set; }

    /// <summary>When Deck last heard which version is the newest.</summary>
    public DateTimeOffset? Checked { get; private set; }

    public event Action? Changed;

    /// <summary>Raised once for each version, when it has been downloaded.</summary>
    public event Action<string>? BecameReady;

    /// <summary>
    /// Call before anything else starts. True means the caller must close Deck now, and it comes back as the new version.
    /// Each version is tried once, so that one that cannot be put in place does not restart Deck for ever.
    /// </summary>
    public bool ApplyAtStart()
    {
        if (State != UpdateState.Ready || !isOn())
            return false;
        try
        {
            if (File.Exists(triedFile) && File.ReadAllText(triedFile) == Version)
                return false;
            Directory.CreateDirectory(Path.GetDirectoryName(triedFile)!);
            File.WriteAllText(triedFile, Version);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Error("Update at start", e);
            return false;
        }

        return Apply(restart: true);
    }

    /// <summary>Call as the last thing before Deck closes because the user chose Exit.</summary>
    public void ApplyAtExit()
    {
        if (State == UpdateState.Ready && isOn())
            Apply(restart: false);
    }

    /// <summary>True means the caller must close Deck now, and it comes back as the new version.</summary>
    public bool Restart() => State == UpdateState.Ready && Apply(restart: true);

    public async Task CheckAsync()
    {
        if (State is UpdateState.NotInstalled or UpdateState.Checking or UpdateState.Downloading)
            return;
        nextAt = clock.GetUtcNow() + Between;
        Show(UpdateState.Checking);
        try
        {
            var newest = await feed.CheckAsync();
            Checked = clock.GetUtcNow();
            if (newest is null || newest == feed.Pending)
            {
                Settle();
                return;
            }

            Version = newest;
            Show(UpdateState.Downloading);
            await feed.DownloadAsync();
            Settle();
            BecameReady?.Invoke(newest);
        }
        catch (Exception e)
        {
            // Whatever went wrong, the version in use still works.
            log.Error("Update check", e);
            nextAt = clock.GetUtcNow() + AfterFailure;
            Settle(Explain(e));
        }
    }

    /// <summary>Call once a second.</summary>
    public void Tick()
    {
        if (isOn() && clock.GetUtcNow() >= nextAt)
            _ = CheckAsync();
    }

    private static string Explain(Exception problem) => problem switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } =>
            "GitHub has had too many requests from this network for now. Deck will try again later.",
        HttpRequestException { StatusCode: { } status } => $"GitHub answered with an error ({(int)status}).",
        HttpRequestException or OperationCanceledException => "GitHub could not be reached. Check that this PC is online.",
        _ => $"The update could not be downloaded: {problem.Message}",
    };

    private void Settle(string? problem = null)
    {
        Version = feed.Pending;
        Show(Version is not null ? UpdateState.Ready : problem is not null ? UpdateState.Failed : UpdateState.Idle, problem);
    }

    private void Show(UpdateState state, string? problem = null)
    {
        (State, Problem) = (state, problem);
        Changed?.Invoke();
    }

    private bool Apply(bool restart)
    {
        try
        {
            feed.ApplyAfterExit(restart);
            return true;
        }
        catch (Exception e)
        {
            log.Error("Update", e);
            Show(State, $"The update could not be started: {e.Message}");
            return false;
        }
    }
}

using Velopack;
using Velopack.Sources;

namespace Deck.App.Updates;

/// <summary>New versions from this project's releases on GitHub.</summary>
/// <param name="folder">A folder to read instead, for testing an update.</param>
/// <param name="restartArguments">What Deck is started with when it comes back.</param>
public sealed class VelopackFeed(string repository, string? folder, string[] restartArguments) : IUpdateFeed
{
    private readonly UpdateManager manager = new(folder is not null
        ? new SimpleFileSource(new DirectoryInfo(folder))
        : new GithubSource(repository, null, prerelease: false));

    private UpdateInfo? found;

    public bool IsInstalled => manager.IsInstalled;
    public string? Pending => IsInstalled ? manager.UpdatePendingRestart?.Version.ToString() : null;

    // Off the UI thread, because putting a download together from its differences is work for the processor.
    public async Task<string?> CheckAsync()
    {
        found = await Task.Run(manager.CheckForUpdatesAsync);
        return found?.TargetFullRelease.Version.ToString();
    }

    public Task DownloadAsync() => Task.Run(() => manager.DownloadUpdatesAsync(found!));

    public void ApplyAfterExit(bool restart) =>
        manager.WaitExitThenApplyUpdates(manager.UpdatePendingRestart, silent: !restart, restart, restartArguments);
}

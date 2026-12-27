using System.Net.Http;
using System.Security.Cryptography;
using Deck.App.Platform;
using Deck.Core.Apps;

namespace Deck.App.Apps;

/// <summary>
/// Finds newer builds of installed apps in the builds lists, and downloads one for the person to review. It never installs anything:
/// a new version can ask for more, so the person sees the same review as when adding.
/// </summary>
/// <param name="installed">The apps there are now.</param>
/// <param name="lists">Where the builds lists are, web addresses or files, in order.</param>
/// <param name="read">Reads a web address or a file.</param>
/// <param name="downloads">Where checked downloads are kept until they are reviewed.</param>
public sealed class AppUpdates(
    Func<IEnumerable<AppManifest>> installed, Func<IReadOnlyList<string>> lists, Func<string, Task<byte[]>> read, string downloads, string runningDeck, Log? log)
{
    private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>For each app that can be updated, its newest build.</summary>
    public IReadOnlyDictionary<string, AppBuild> Available { get; private set; } = new Dictionary<string, AppBuild>();

    /// <summary>Why lists or builds were left out at the last look.</summary>
    public IReadOnlyList<string> Problems { get; private set; } = [];

    public event Action? Changed;

    public static Task<byte[]> ReadAsync(string location) =>
        AppBuilds.IsWeb(location) ? Web.GetByteArrayAsync(location) : File.ReadAllBytesAsync(location);

    public async Task CheckAsync()
    {
        var builds = await BuildsAsync();
        Available = installed()
            .Select(app => AppBuilds.Offer(builds, app.Id, app.Version, runningDeck))
            .OfType<AppBuild>()
            .ToDictionary(b => b.Id);
        Changed?.Invoke();
    }

    /// <summary>The newest build of an app that can be added here, or null when no list has one.</summary>
    public async Task<AppBuild?> FindAsync(string id) => AppBuilds.Offer(await BuildsAsync(), id, "0.0", runningDeck);

    /// <summary>A file that matches its checksum, or why there is none.</summary>
    public async Task<(string? Path, string? Problem)> DownloadAsync(AppBuild build)
    {
        byte[] bytes;
        try
        {
            bytes = await read(build.File!);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException)
        {
            log?.Error($"Could not download {build.Name} {build.Version}", e);
            return (null, $"{build.Name} {build.Version} could not be downloaded. ({e.Message})");
        }

        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != build.Sha256)
        {
            log?.Error($"The download of {build.Name} {build.Version} did not match its checksum");
            return (null, $"The download of {build.Name} {build.Version} did not match its checksum, so it was not kept.");
        }

        // ponytail: one file per build, kept until the next download of it; clear the folder if it ever grows.
        Directory.CreateDirectory(downloads);
        var path = Path.Combine(downloads, $"{build.Id}-{build.Version}.zip");
        await File.WriteAllBytesAsync(path, bytes);
        return (path, null);
    }

    private async Task<List<AppBuild>> BuildsAsync()
    {
        List<AppBuild> builds = [];
        List<string> problems = [];
        foreach (var list in lists())
        {
            try
            {
                var text = System.Text.Encoding.UTF8.GetString(await read(list));
                builds.AddRange(AppBuilds.Parse(text, list, out var found));
                problems.AddRange(found.Select(p => $"{list}: {p}"));
            }
            catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException or ArgumentException or NotSupportedException or FormatException)
            {
                problems.Add($"{list} could not be read. ({e.Message})");
            }
        }

        Problems = problems;
        foreach (var problem in problems)
            log?.Error(problem);
        return builds;
    }
}

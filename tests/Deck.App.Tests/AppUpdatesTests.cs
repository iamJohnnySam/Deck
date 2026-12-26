using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Deck.App.Apps;
using Deck.Core.Apps;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class AppUpdatesTests
{
    private static readonly byte[] Zip = Encoding.UTF8.GetBytes("zip bytes");
    private static readonly string Hash = Convert.ToHexStringLower(SHA256.HashData(Zip));

    private static string List(string version, string hash) => $$"""
        { "builds": [ { "id": "io.example.viewer", "name": "Viewer", "type": "window", "version": "{{version}}", "file": "https://example.com/v.zip", "sha256": "{{hash}}" } ] }
        """;

    private static AppManifest Installed(string version) =>
        AppManifest.Parse($$"""{ "manifestVersion": 1, "id": "io.example.viewer", "name": "Viewer", "version": "{{version}}", "type": "window", "entry": "Viewer.exe" }""", out _)!;

    private static AppUpdates Make(TempFolder folder, Dictionary<string, string> lists, string installed = "1.0.0") => new(
        () => [Installed(installed)],
        () => [.. lists.Keys],
        location => location == "https://example.com/v.zip" ? Task.FromResult(Zip)
            : lists.TryGetValue(location, out var json) && json != "offline" ? Task.FromResult(Encoding.UTF8.GetBytes(json))
            : Task.FromException<byte[]>(new HttpRequestException("offline")),
        folder.Path, "0.11.0", null);

    [Fact]
    public async Task Finds_updates_in_every_list_and_goes_on_past_one_it_cannot_read()
    {
        using var folder = new TempFolder();
        var updates = Make(folder, new() { ["https://a.example/builds.json"] = "offline", ["https://b.example/builds.json"] = List("1.1.0", Hash) });
        var changed = 0;
        updates.Changed += () => changed++;
        await updates.CheckAsync();
        Assert.Equal("1.1.0", updates.Available["io.example.viewer"].Version);
        Assert.Contains(updates.Problems, p => p.Contains("a.example", StringComparison.Ordinal));
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task Offers_nothing_for_an_app_that_is_up_to_date()
    {
        using var folder = new TempFolder();
        var updates = Make(folder, new() { ["https://b.example/builds.json"] = List("1.1.0", Hash) }, installed: "1.1.0");
        await updates.CheckAsync();
        Assert.Empty(updates.Available);
    }

    [Fact]
    public async Task Finds_an_app_by_id_to_add_it()
    {
        using var folder = new TempFolder();
        var updates = Make(folder, new() { ["https://b.example/builds.json"] = List("1.1.0", Hash) });
        Assert.Equal("1.1.0", (await updates.FindAsync("io.example.viewer"))?.Version);
        Assert.Null(await updates.FindAsync("io.example.other"));
    }

    [Fact]
    public async Task Keeps_a_download_only_when_it_matches_its_checksum()
    {
        using var folder = new TempFolder();
        var updates = Make(folder, []);
        var build = new AppBuild("io.example.viewer", "Viewer", AppKind.Window, "1.1.0", "https://example.com/v.zip", Hash, null);

        var (path, problem) = await updates.DownloadAsync(build);
        Assert.Null(problem);
        Assert.Equal(Zip, File.ReadAllBytes(path!));

        (path, problem) = await updates.DownloadAsync(build with { Version = "1.2.0", Sha256 = new string('0', 64) });
        Assert.Null(path);
        Assert.Contains("did not match", problem, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(folder.Path));
    }
}

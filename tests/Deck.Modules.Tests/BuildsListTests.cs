using Deck.Core.Apps;

namespace Deck.Modules.Tests;

/// <summary>modules/builds.json is what everyone's Deck reads for app updates.</summary>
public class BuildsListTests
{
    [Fact]
    public void The_builds_list_reads_and_has_every_module_at_its_version()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "modules", "builds.json");
        var builds = AppBuilds.Parse(File.ReadAllText(path), path, out var problems);
        Assert.Empty(problems);
        foreach (var folder in Directory.GetDirectories(Path.Combine(AppContext.BaseDirectory, "modules")))
        {
            var manifest = AppManifest.Parse(File.ReadAllText(Path.Combine(folder, "deck.json")), out _)!;
            Assert.Contains(builds, b => b.Id == manifest.Id && b.Version == manifest.Version);
        }
    }
}

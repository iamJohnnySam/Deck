using Deck.Core.Apps;

namespace Deck.Modules.Tests;

/// <summary>A module's description, read from its deck.json as Deck reads it.</summary>
public static class ModuleDescriptor
{
    public static AppDescriptor Of(string id)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "modules", id);
        var manifest = AppManifest.Parse(File.ReadAllText(Path.Combine(folder, "deck.json")), out var problems);
        Assert.True(manifest is not null, string.Join(" ", problems));
        return manifest.Describe(folder);
    }
}

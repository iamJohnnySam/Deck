using Deck.Core.Apps;
using Deck.Core.Settings;

namespace Deck.App.Apps;

/// <summary>The modules that come with Deck, in its install folder. Deck adds them for the user and keeps them up to date, unless the user removed them.</summary>
public static class BundledModules
{
    /// <summary>Runs before the installed apps are loaded. Returns why a module could not be added, in words for the user.</summary>
    public static IReadOnlyList<string> Add(string bundledRoot, AppManager manager, LiveSettings<MachineSettings> machine)
    {
        if (!Directory.Exists(bundledRoot))
            return [];
        List<string> problems = [];
        foreach (var folder in Directory.GetDirectories(bundledRoot).Where(f => File.Exists(Path.Combine(f, "deck.json"))))
        {
            if (AppManifest.Parse(File.ReadAllText(Path.Combine(folder, "deck.json")), out _) is not { } bundled)
                continue;
            var installed = manager.Find(bundled.Id);
            if (installed is null
                    ? machine.Current.ModulesAdded.Contains(bundled.Id)
                    : BuiltFor(installed.Folder, installed.Manifest) == BuiltFor(folder, bundled))
                continue;

            using var package = manager.Open(folder, out var found);
            if ((package is null ? string.Join(" ", found) : manager.InstallBundled(package)) is { Length: > 0 } problem)
            {
                problems.Add($"{bundled.Name}: {problem}");
                continue;
            }

            if (!machine.Current.ModulesAdded.Contains(bundled.Id))
                machine.Update(m => m with { ModulesAdded = [.. m.ModulesAdded, bundled.Id] });
        }

        return problems;
    }

    private static Version? BuiltFor(string folder, AppManifest manifest)
    {
        try
        {
            return ModuleLoader.BuiltFor(Path.Combine(folder, manifest.Entry));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return null;
        }
    }
}

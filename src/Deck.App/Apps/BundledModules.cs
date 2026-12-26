using Deck.Core.Apps;
using Deck.Core.Settings;

namespace Deck.App.Apps;

/// <summary>The modules that come with Deck, in its install folder. Deck adds them for the user and keeps them the same as the bundled copy, unless the user removed them.</summary>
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
            try
            {
                if (AppManifest.Parse(File.ReadAllText(Path.Combine(folder, "deck.json")), out _) is not { Kind: AppKind.Module } bundled)
                    continue;
                // An app of the user's own with the same id, added after they removed Deck's, is theirs.
                var installed = manager.Find(bundled.Id);
                if (installed is null
                        ? machine.Current.ModulesAdded.Contains(bundled.Id)
                        : installed.Manifest.Kind != AppKind.Module || Same(installed, folder, bundled))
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
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{Path.GetFileName(folder)}: {e.Message}");
            }
        }

        return problems;
    }

    /// <summary>The installed copy is the bundled one when its library and deck.json are the same, so a rebuild for the same Deck is picked up too.</summary>
    private static bool Same(InstalledApp installed, string folder, AppManifest bundled)
    {
        try
        {
            return File.ReadAllBytes(Path.Combine(installed.Folder, installed.Manifest.Entry)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(folder, bundled.Entry)))
                && File.ReadAllBytes(Path.Combine(installed.Folder, "deck.json")).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "deck.json")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

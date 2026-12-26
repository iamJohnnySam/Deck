using System.ComponentModel;
using Deck.Core.Apps;
using Deck.Core.Storage;

namespace Deck.App.Apps;

/// <summary>Adds, updates and removes apps while Deck runs.</summary>
public sealed class AppManager(AppLibrary library, AppCatalog catalog, AppSettingsRegistry settings, SaveFolderSync sync, DeckPaths paths, Func<InstalledApp, IDeckApp> create)
{
    public AppCatalog Catalog => catalog;

    /// <summary>Installed apps whose files are damaged. Adding one again repairs it.</summary>
    public IReadOnlyList<string> Unreadable => library.Unreadable;

    /// <summary>Why modules were left out at the last load, in words for the user.</summary>
    public IReadOnlyList<string> LoadProblems { get; private set; } = [];

    /// <summary>An app that cannot be made is left out, so it cannot stop the others.</summary>
    public void LoadInstalled()
    {
        List<string> problems = [];
        foreach (var app in library.All.Where(a => !IsBuiltIn(a.Manifest.Id)))
        {
            catalog.Put(Make(app, out var problem));
            if (problem is not null)
                problems.Add(problem);
        }

        LoadProblems = problems;
    }

    /// <summary>Checks a copy of the app. Nothing is installed yet.</summary>
    public AppPackage? Open(string path, out IReadOnlyList<string> problems)
    {
        var package = AppPackage.Open(path, Path.Combine(paths.Root, "incoming"), out problems);
        if (package is null)
            return null;
        try
        {
            if (IsBuiltIn(package.Manifest.Id))
                throw new ModuleException($"The id '{package.Manifest.Id}' belongs to one of Deck's own tools. The app needs a different one.");
            if (package.Manifest.Kind == AppKind.Module)
                ModuleLoader.CheckVersion(Path.Combine(package.Folder, package.Manifest.Entry), package.Manifest.Name, ModuleLoader.Running);
            return package;
        }
        catch (Exception e) when (e is ModuleException or IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            problems = [e.Message];
            package.Dispose();
            return null;
        }
    }

    /// <summary>Call once the user has agreed to what the app asks for. Returns a message when it could not be installed.</summary>
    public string? Install(AppPackage package)
    {
        try
        {
            var id = package.Manifest.Id;
            var wasOff = catalog.All.Any(a => a.Descriptor.Id == id) && !catalog.StateOf(id).Enabled;
            catalog.Put(Make(library.Install(package), out var problem));
            catalog.Approve(id);
            if (wasOff)
                catalog.SetEnabled(id, false);
            return problem;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return InUse(package.Manifest.Name, e);
        }
    }

    /// <summary>An app that cannot be made stands in the catalog as a note of why, so it can still be found in Settings and removed.</summary>
    private IDeckApp Make(InstalledApp app, out string? problem)
    {
        try
        {
            problem = null;
            return create(app);
        }
        catch (ModuleException e)
        {
            problem = e.Message;
            return new NotLoadedApp(app, e.Message);
        }
    }

    /// <summary>
    /// Installs a module that comes with Deck. Deck agrees to what it asks for on the user's behalf, and leaves whether it is on,
    /// hidden and where it is on the toolbar as the user had them, so a tool that was built into Deck keeps its place.
    /// </summary>
    public string? InstallBundled(AppPackage package)
    {
        try
        {
            library.Install(package);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return InUse(package.Manifest.Name, e);
        }

        catalog.Update(package.Manifest.Id, s => s with { Approved = [.. package.Manifest.Describe(package.Folder).Asks] });
        return null;
    }

    public InstalledApp? Find(string id) => library.All.FirstOrDefault(a => a.Manifest.Id == id);

    /// <summary>Saved data stays unless the user chose to delete it, which also deletes it from the save folder and other PCs.</summary>
    public string? Remove(string id, bool deleteData)
    {
        if (catalog.All.FirstOrDefault(a => a.Descriptor.Id == id)?.Descriptor is not { Kind: not AppKind.BuiltIn } app)
            return null;
        try
        {
            library.Remove(id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return InUse(app.Name, e);
        }

        catalog.Remove(id);
        return deleteData ? DeleteData(app) : null;
    }

    private static string InUse(string name, Exception e) => $"Close {name}, then try again. ({e.Message})";

    private bool IsBuiltIn(string id) => catalog.All.Any(a => a.Descriptor.Id == id && a.Descriptor.Kind == AppKind.BuiltIn);

    private string? DeleteData(AppDescriptor app)
    {
        var folder = Path.Combine(paths.Data, "apps", app.Id);
        try
        {
            settings.For(app).DeleteSecrets();
            var found = Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(paths.Data, f))
                : [];
            string[] usual = [Path.Combine("apps", app.Id, "settings.json"), Path.Combine("apps", app.Id, "data.json")];
            Directory.CreateDirectory(folder);
            foreach (var file in found.Union(usual, StringComparer.OrdinalIgnoreCase).ToList())
                sync.Delete(file);
            Directory.Delete(folder, recursive: true);
            foreach (var local in new[] { paths.AppsLocal, paths.AppsLive }.Select(f => Path.Combine(f, $"{app.Id}.json")).Where(File.Exists))
                File.Delete(local);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return $"{app.Name} was removed, but some of its saved data could not be deleted: {e.Message}";
        }
    }
}

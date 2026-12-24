using Deck.Core.Storage;

namespace Deck.Core.Apps;

public sealed record InstalledApp(AppManifest Manifest, string Folder);

/// <summary>The added apps installed on this PC, one folder each, named by app id.</summary>
public sealed class AppLibrary
{
    // App ids cannot start with a dot, so these never clash with an app.
    private const string Replaced = ".old-";
    private const string Removed = ".removed-";
    private readonly string root;

    public AppLibrary(string root)
    {
        this.root = root;
        FinishInterruptedWork();
    }

    /// <summary>Apps that can be read. A broken one is left out, so it cannot stop the others.</summary>
    public IReadOnlyList<InstalledApp> All => [.. Folders.Select(Read).OfType<InstalledApp>()];

    /// <summary>The ids of installed apps that cannot be read.</summary>
    public IReadOnlyList<string> Unreadable => [.. Folders.Where(f => Read(f) is null).Select(f => Path.GetFileName(f))];

    private IEnumerable<string> Folders =>
        !Directory.Exists(root) ? [] : Directory.GetDirectories(root).Where(f => !Path.GetFileName(f).StartsWith('.')).Order();

    /// <summary>Installs or updates. If it fails, the version that was there stays.</summary>
    public InstalledApp Install(AppPackage package)
    {
        var target = FolderOf(package.Manifest.Id);
        var old = Path.Combine(root, Replaced + package.Manifest.Id);
        Directory.CreateDirectory(root);
        Delete(old);

        var isUpdate = Directory.Exists(target);
        if (isUpdate)
            Move(target, old);
        try
        {
            Move(package.Folder, target);
        }
        catch when (isUpdate)
        {
            Move(old, target);
            throw;
        }

        TryDelete(old);
        return new(package.Manifest, target);
    }

    public void Remove(string id)
    {
        var folder = FolderOf(id);
        if (!Directory.Exists(folder))
            return;

        // Moved aside first, so an app in use is either whole or gone, never half deleted.
        var aside = Path.Combine(root, Removed + id);
        Delete(aside);
        Move(folder, aside);
        TryDelete(aside);
    }

    private string FolderOf(string id) => AppDescriptor.IsValidId(id)
        ? Path.Combine(root, id)
        : throw new ArgumentException($"'{id}' is not a valid app id.", nameof(id));

    private static InstalledApp? Read(string folder)
    {
        try
        {
            return AppManifest.Parse(File.ReadAllText(Path.Combine(folder, "deck.json")), out _) is { } manifest
                && manifest.Id == Path.GetFileName(folder) ? new(manifest, folder) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void FinishInterruptedWork()
    {
        if (!Directory.Exists(root))
            return;
        foreach (var folder in Directory.GetDirectories(root, ".*"))
        {
            var name = Path.GetFileName(folder);
            if (name.StartsWith(Removed, StringComparison.Ordinal))
                TryDelete(folder);
            if (!name.StartsWith(Replaced, StringComparison.Ordinal))
                continue;

            var target = Path.Combine(root, name[Replaced.Length..]);
            if (Directory.Exists(target))
                TryDelete(folder);
            else
                Try(() => Directory.Move(folder, target));
        }
    }

    private static void Move(string from, string to) => AtomicFile.WaitWhileInUse(() =>
    {
        Directory.Move(from, to);
        return true;
    });

    private static void Delete(string folder)
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private static void TryDelete(string folder) => Try(() => Delete(folder));

    /// <summary>What cannot be tidied now is tidied at the next start.</summary>
    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

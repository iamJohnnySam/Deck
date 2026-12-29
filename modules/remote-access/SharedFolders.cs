using System.IO;

namespace Deck.Modules.RemoteAccess;

/// <summary>A file or folder as the other PC sees it.</summary>
public sealed record Entry(string Name, bool IsFolder, long Size, DateTimeOffset Changed);

/// <summary>A refusal or problem to show the person, with nothing private in it.</summary>
public sealed class RemoteException(string message) : Exception(message);

/// <summary>
/// The folders this PC shares, and the only way a path from the other PC becomes a path here. A path names a shared folder by
/// its top-level name, then parts separated by "/". Links inside a shared folder are never followed, so nothing outside can be
/// reached through one.
/// </summary>
public sealed class SharedFolders
{
    private static readonly char[] Invalid = [.. Path.GetInvalidFileNameChars()];
    private readonly List<(string Top, string Folder)> folders;

    private SharedFolders(List<(string Top, string Folder)> folders) => this.folders = folders;

    /// <summary>The folders in a setting, separated by ";". Ones that are missing are left out.</summary>
    public static SharedFolders Parse(string setting)
    {
        var found = new List<(string Top, string Folder)>();
        foreach (var part in setting.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string full;
            try
            {
                full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(part));
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (!Directory.Exists(full))
                continue;
            var name = Path.GetFileName(full) is { Length: > 0 } own ? own : full.TrimEnd(':', '\\');
            var top = name;
            for (var n = 2; found.Any(f => string.Equals(f.Top, top, StringComparison.OrdinalIgnoreCase)); n++)
                top = $"{name} ({n})";
            found.Add((top, full));
        }

        return new(found);
    }

    public IReadOnlyList<string> Tops => [.. folders.Select(f => f.Top)];

    /// <summary>The full path here, or null when the path is not inside a shared folder.</summary>
    public string? Resolve(string path)
    {
        var parts = path.Split('/');
        if (parts.Any(p => p.Length == 0 || p is "." or ".." || p.IndexOfAny(Invalid) >= 0 || p != p.TrimEnd(' ', '.')))
            return null;
        if (folders.FirstOrDefault(f => string.Equals(f.Top, parts[0], StringComparison.OrdinalIgnoreCase)) is not { Folder: { } root })
            return null;

        var full = root;
        foreach (var part in parts.Skip(1))
        {
            full = Path.Combine(full, part);
            FileSystemInfo here = Directory.Exists(full) ? new DirectoryInfo(full) : new FileInfo(full);
            if (here.Exists && here.LinkTarget is not null)
                return null;
        }

        full = Path.GetFullPath(full);
        var inside = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return full == root || full.StartsWith(inside, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    /// <summary>What is in a shared folder; "" lists the shared folders themselves.</summary>
    public IReadOnlyList<Entry> List(string path)
    {
        if (path.Length == 0)
            return [.. folders.Select(f => new Entry(f.Top, true, 0, Directory.GetLastWriteTimeUtc(f.Folder)))];
        if (Resolve(path) is not { } full || !Directory.Exists(full))
            throw new RemoteException("That folder is not shared.");

        return [.. new DirectoryInfo(full).EnumerateFileSystemInfos()
            .Where(i => i.LinkTarget is null)
            .OrderBy(i => i is FileInfo).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .Select(i => new Entry(i.Name, i is DirectoryInfo, i is FileInfo f ? f.Length : 0, i.LastWriteTimeUtc))];
    }
}

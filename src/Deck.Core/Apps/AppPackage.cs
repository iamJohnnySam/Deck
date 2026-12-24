using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Deck.Core.Apps;

/// <summary>An app someone wants to add: a checked copy of their folder or zip, in a working folder of its own.</summary>
public sealed partial class AppPackage : IDisposable
{
    public const int MaxFiles = 2000;
    private const int MaxManifestBytes = 64 * 1024;
    private readonly string workFolder;

    private AppPackage(AppManifest manifest, string folder, string workFolder) =>
        (Manifest, Folder, this.workFolder) = (manifest, folder, workFolder);

    public AppManifest Manifest { get; }
    public string Folder { get; }

    /// <summary>The working folder must be on the same drive as the installed apps, so installing is a single move.</summary>
    public static AppPackage? Open(string folderOrZip, string workFolder, out IReadOnlyList<string> problems, long maxBytes = 200_000_000)
    {
        var work = Path.Combine(workFolder, Guid.NewGuid().ToString("N"));
        AppPackage? package = null;
        try
        {
            Directory.CreateDirectory(work);
            if (Directory.Exists(folderOrZip))
                CopyFolder(folderOrZip, work, maxBytes);
            else if (File.Exists(folderOrZip))
                Unpack(folderOrZip, work, maxBytes);
            else
                throw new RefusedException("That file or folder was not found.");

            package = Check(work, out problems);
        }
        catch (RefusedException e)
        {
            problems = [e.Message];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            problems = [$"The app could not be read: {e.Message}"];
        }

        if (package is null)
            Clear(work);
        return package;
    }

    public void Dispose() => Clear(workFolder);

    /// <summary>True for a relative path that stays inside its folder and means the same thing to every program.</summary>
    internal static bool IsSafePath(string path) => path.Split('/', '\\').All(part =>
        part.Length > 0 && part[^1] is not ('.' or ' ')
        && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !DeviceName().IsMatch(part));

    private static AppPackage? Check(string work, out IReadOnlyList<string> problems)
    {
        var folder = work;
        if (!File.Exists(Path.Combine(folder, "deck.json"))
            && Directory.GetFiles(folder).Length == 0 && Directory.GetDirectories(folder) is [var only])
            folder = only;

        var manifestFile = new FileInfo(Path.Combine(folder, "deck.json"));
        if (!manifestFile.Exists)
            throw new RefusedException("deck.json was not found. It must be at the top of the app's folder.");
        if (manifestFile.Length > MaxManifestBytes)
            throw new RefusedException("deck.json is larger than 64 KB.");

        if (AppManifest.Parse(File.ReadAllText(manifestFile.FullName), out problems) is not { } manifest)
            return null;

        problems = [.. new[] { manifest.Entry, manifest.Icon }
            .Where(f => f is not null && !File.Exists(Path.Combine(folder, f)))
            .Select(f => $"The file '{f}' is named in deck.json but is not in the app.")];
        return problems.Count == 0 ? new(manifest, folder, work) : null;
    }

    private static void Unpack(string path, string work, long maxBytes)
    {
        ZipArchive zip;
        try
        {
            zip = ZipFile.OpenRead(path);
        }
        catch (InvalidDataException)
        {
            throw new RefusedException("This is not a zip file that Deck can read.");
        }

        using (zip)
        {
            if (zip.Entries.Count > MaxFiles)
                throw TooMany();

            // Every name is checked before anything is written.
            foreach (var entry in zip.Entries)
            {
                if (!IsSafePath(IsFolder(entry) ? entry.FullName[..^1] : entry.FullName))
                    throw new RefusedException($"The zip holds an unsafe path: {entry.FullName}");
                if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                    throw LinkFound(entry.FullName);
            }

            var budget = maxBytes;
            foreach (var entry in zip.Entries.Where(e => !IsFolder(e)))
            {
                using var from = entry.Open();
                Copy(from, Path.Combine(work, entry.FullName), ref budget);
            }
        }

        static bool IsFolder(ZipArchiveEntry entry) => entry.FullName is [_, .., '/' or '\\'];
    }

    private static void CopyFolder(string source, string work, long maxBytes)
    {
        // Checked first, so choosing the wrong folder does not copy it.
        if (!File.Exists(Path.Combine(source, "deck.json")))
            throw new RefusedException("deck.json was not found. It must be at the top of the app's folder.");

        var (budget, files) = (maxBytes, 0);
        var waiting = new Stack<DirectoryInfo>([new DirectoryInfo(source)]);
        while (waiting.TryPop(out var folder))
        {
            foreach (var item in folder.EnumerateFileSystemInfos())
            {
                var name = Path.GetRelativePath(source, item.FullName);
                if (item.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (item.LinkTarget is not null)
                    throw LinkFound(name);
                if (item is DirectoryInfo child)
                {
                    waiting.Push(child);
                    continue;
                }

                if (++files > MaxFiles)
                    throw TooMany();
                using var from = File.OpenRead(item.FullName);
                Copy(from, Path.Combine(work, name), ref budget);
            }
        }
    }

    /// <summary>Counts the bytes that really arrive, because a zip can lie about its sizes.</summary>
    private static void Copy(Stream from, string to, ref long budget)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        using var file = new FileStream(to, FileMode.CreateNew, FileAccess.Write);
        var buffer = new byte[81920];
        int read;
        while ((read = from.Read(buffer)) > 0)
        {
            if ((budget -= read) < 0)
                throw new RefusedException("The app is too large.");
            file.Write(buffer, 0, read);
        }
    }

    private static RefusedException TooMany() => new($"The app has too many files. The most Deck accepts is {MaxFiles}.");

    private static RefusedException LinkFound(string name) => new($"The app holds a link to another place, which Deck does not accept: {name}");

    private static void Clear(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left over working files do no harm.
        }
    }

    [GeneratedRegex(@"\A(con|prn|aux|nul|com[0-9]|lpt[0-9])\s*(\.|\z)", RegexOptions.IgnoreCase)]
    private static partial Regex DeviceName();

    private sealed class RefusedException(string message) : Exception(message);
}

using System.Security.Cryptography;
using System.Text.Json;

namespace Deck.Core.Storage;

public enum SyncState { UpToDate, FolderUnavailable, Failed }

public sealed record SyncReport(SyncState State, IReadOnlyList<string> UpdatedLocally, IReadOnlyList<string> ConflictCopies, string? Error,
    IReadOnlyList<string>? DamagedCopies = null);

/// <summary>
/// Keeps the local working copy and the save folder the same. A missing file is never read as a deletion:
/// only <see cref="Delete"/> removes files, by leaving a dated marker for other PCs.
/// </summary>
public sealed class SaveFolderSync(string localRoot, string baselineFile, TimeProvider clock, JsonFileStore? localStore = null)
{
    private const string ConflictMarker = ".conflict-";
    private const string DeletedFolder = ".deck/deleted";

    // Only Deck's own files are touched, because people may choose a folder that holds other things.
    private static readonly string[] SyncedFiles = ["appearance.json"];
    private static readonly string[] SyncedFolders = ["apps", "notes"];

    private readonly SemaphoreSlim oneAtATime = new(1, 1);
    private readonly Lock stateGate = new();
    private readonly Lock localGate = localStore?.Gate ?? new();
    private State? state;

    private sealed record State
    {
        public string Folder { get; set; } = "";
        public Dictionary<string, string> Hashes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, DateTime> Deletions { get; init; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Conflict copies that nobody has dealt with yet.</summary>
        public List<string> Conflicts { get; init => field = value ?? []; } = [];
    }

    private sealed record Deletion(DateTime DeletedAt);

    private sealed record Snapshot(byte[] Content, string Hash, DateTime Modified);

    private sealed class Results
    {
        public List<string> Updated { get; } = [];
        public List<string> Conflicts { get; } = [];
        public List<string> Damaged { get; } = [];
        public List<string> Errors { get; } = [];
    }

    public async Task<SyncReport> SyncAsync(string saveFolder, CancellationToken ct = default)
    {
        await oneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Sync(saveFolder, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    /// <summary>Deletes a file here now, and from the save folder and other PCs at their next sync.</summary>
    public void Delete(string relativePath)
    {
        var file = Normalise(relativePath);
        lock (stateGate)
        {
            var current = LoadState();
            current.Deletions[file] = clock.GetUtcNow().UtcDateTime;
            SaveState(current);
            DeleteIfThere(Path.Combine(localRoot, file));
        }
    }

    /// <summary>Call when the local copy was lost, so that whatever replaces it cannot silently win over the save folder.</summary>
    public void Forget(string relativePath)
    {
        lock (stateGate)
        {
            var current = LoadState();
            if (current.Hashes.Remove(Normalise(relativePath)))
                SaveState(current);
        }
    }

    /// <summary>Conflict copies that nobody has dealt with yet, kept across restarts.</summary>
    internal IReadOnlyList<string> PendingConflicts
    {
        get
        {
            lock (stateGate)
                return [.. LoadState().Conflicts];
        }
    }

    internal void ConflictDone(string copy)
    {
        lock (stateGate)
        {
            var current = LoadState();
            if (current.Conflicts.Remove(copy))
                SaveState(current);
        }
    }

    private SyncReport Sync(string saveFolder, CancellationToken ct)
    {
        try
        {
            if (!Directory.Exists(Path.GetPathRoot(Path.GetFullPath(saveFolder))))
                return new(SyncState.FolderUnavailable, [], [], null);
            Directory.CreateDirectory(saveFolder);
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            return new(SyncState.FolderUnavailable, [], [], e.Message);
        }

        var results = new Results();
        List<string> files;
        lock (stateGate)
        {
            var current = LoadState();
            if (!current.Folder.Equals(saveFolder, StringComparison.OrdinalIgnoreCase))
            {
                current.Folder = saveFolder;
                current.Hashes.Clear();
            }

            files = [.. current.Deletions.Keys];
        }

        try
        {
            files.AddRange(FindFiles(localRoot));
            files.AddRange(FindFiles(saveFolder));
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            return new(SyncState.Failed, [], [], e.Message);
        }

        foreach (var file in files.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                SyncFile(file, saveFolder, results);
            }
            catch (Exception e) when (IsFileProblem(e) || e is JsonException)
            {
                results.Errors.Add($"{file}: {e.Message}");
            }
        }

        lock (stateGate)
            SaveState(LoadState());

        return new(
            results.Errors.Count == 0 ? SyncState.UpToDate : SyncState.Failed,
            results.Updated,
            results.Conflicts,
            results.Errors.Count == 0 ? null : string.Join(Environment.NewLine, results.Errors),
            results.Damaged);
    }

    private void SyncFile(string file, string saveFolder, Results results)
    {
        var localPath = Path.Combine(localRoot, file);
        var sharedPath = Path.Combine(saveFolder, file);
        var markerPath = Path.Combine(saveFolder, DeletedFolder, file);
        var baseline = GetHash(file);
        var local = Read(localPath);
        var shared = Read(sharedPath);

        if (local is not null && !IsJson(local.Content))
        {
            // Never send a damaged file on. With it out of the way, the save folder's copy comes back below.
            results.Damaged.Add(JsonFileStore.SetAside(localPath, clock));
            SetHash(file, null);
            (local, baseline) = (null, null);
        }

        if (PendingDeletion(file) is { } deletedHere)
        {
            var changedElsewhere = shared is not null && shared.Hash != baseline && (baseline is not null || shared.Modified > deletedHere);
            if (local is null && !changedElsewhere)
            {
                AtomicFile.Write(markerPath, JsonSerializer.SerializeToUtf8Bytes(new Deletion(deletedHere), JsonFileStore.Options));
                DeleteIfThere(sharedPath);
                SetHash(file, null);
                ClearDeletion(file);
                return;
            }

            ClearDeletion(file);
        }

        if (Read(markerPath) is { } marker)
        {
            var deletedAt = JsonSerializer.Deserialize<Deletion>(marker.Content, JsonFileStore.Options)?.DeletedAt ?? default;
            var sharedIsNewer = shared?.Modified > deletedAt;
            // A change that the deleting PC never saw is kept, whenever it was made.
            var localIsNewer = local is not null && local.Hash != baseline && (baseline is not null || local.Modified > deletedAt);
            if (!sharedIsNewer && !localIsNewer)
            {
                DeleteIfThere(sharedPath);
                lock (localGate)
                {
                    // Saved again since it was read, so it is newer than the deletion. The next sync sends it.
                    if (Read(localPath)?.Hash != local?.Hash)
                        return;
                    if (local is not null)
                    {
                        DeleteIfThere(localPath);
                        results.Updated.Add(file);
                    }
                }

                SetHash(file, null);
                return;
            }

            DeleteIfThere(markerPath);
        }

        if (local is null && shared is null)
        {
            SetHash(file, null);
            return;
        }

        if (local?.Hash == shared?.Hash)
        {
            SetHash(file, local!.Hash);
            return;
        }

        if (shared is null || (local is not null && shared.Hash == baseline))
        {
            Put(sharedPath, local!);
            SetHash(file, local!.Hash);
            return;
        }

        // The save folder's version is about to be used, so it must be complete.
        using (JsonDocument.Parse(shared.Content))
        {
        }

        if (local is null || local.Hash == baseline)
        {
            TakeShared();
            return;
        }

        var keepLocal = baseline is not null && local.Modified > shared.Modified;
        var copy = WriteConflictCopy(sharedPath, keepLocal ? shared : local);
        results.Conflicts.Add(copy);
        lock (stateGate)
        {
            var current = LoadState();
            current.Conflicts.Add(copy);
            SaveState(current);
        }

        if (keepLocal)
        {
            Put(sharedPath, local);
            SetHash(file, local.Hash);
        }
        else
        {
            TakeShared();
        }

        void TakeShared()
        {
            // Skip if the file changed or was deleted since it was read; the next sync handles it.
            lock (localGate)
            {
                if (Read(localPath)?.Hash != local?.Hash || PendingDeletion(file) is not null)
                    return;
                Put(localPath, shared);
            }

            SetHash(file, shared.Hash);
            results.Updated.Add(file);
        }
    }

    private string WriteConflictCopy(string sharedPath, Snapshot loser)
    {
        var stem = Path.Combine(Path.GetDirectoryName(sharedPath)!, Path.GetFileNameWithoutExtension(sharedPath));
        var stamp = clock.GetLocalNow().ToString("yyyyMMdd-HHmmss");
        var copy = $"{stem}{ConflictMarker}{stamp}.json";
        for (var i = 2; File.Exists(copy); i++)
            copy = $"{stem}{ConflictMarker}{stamp}-{i}.json";
        Put(copy, loser);
        return copy;
    }

    private static void Put(string path, Snapshot snapshot)
    {
        AtomicFile.Write(path, snapshot.Content);
        File.SetLastWriteTimeUtc(path, snapshot.Modified);
    }

    private static Snapshot? Read(string path)
    {
        if (!File.Exists(path))
            return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var content = memory.ToArray();
        return new(content, Convert.ToHexString(SHA256.HashData(content)), File.GetLastWriteTimeUtc(path));
    }

    // File.Delete accepts a missing file, but not a missing folder.
    private static void DeleteIfThere(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }

    private static IEnumerable<string> FindFiles(string root)
    {
        var files = SyncedFiles.Select(f => Path.Combine(root, f)).Where(File.Exists);
        var nested = SyncedFolders.Select(f => Path.Combine(root, f)).Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*.json", SearchOption.AllDirectories));
        return files.Concat(nested)
            .Where(IsSettingsFile)
            .Select(f => Normalise(Path.GetRelativePath(root, f)));
    }

    internal static bool IsSettingsFile(string path)
    {
        var name = Path.GetFileName(path);
        return name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            && !name.Contains(ConflictMarker, StringComparison.OrdinalIgnoreCase)
            && !name.Contains(JsonFileStore.DamagedMarker, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalise(string path) => path.Replace('\\', '/');

    internal static bool IsJson(byte[] content)
    {
        try
        {
            using (JsonDocument.Parse(content))
                return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsFileProblem(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private string? GetHash(string file)
    {
        lock (stateGate)
            return LoadState().Hashes.GetValueOrDefault(file);
    }

    private void SetHash(string file, string? hash)
    {
        lock (stateGate)
        {
            if (hash is null)
                LoadState().Hashes.Remove(file);
            else
                LoadState().Hashes[file] = hash;
        }
    }

    private DateTime? PendingDeletion(string file)
    {
        lock (stateGate)
            return LoadState().Deletions.TryGetValue(file, out var time) ? time : null;
    }

    private void ClearDeletion(string file)
    {
        lock (stateGate)
            LoadState().Deletions.Remove(file);
    }

    private State LoadState()
    {
        if (state is not null)
            return state;

        try
        {
            if (File.Exists(baselineFile) && JsonSerializer.Deserialize<State>(File.ReadAllText(baselineFile), JsonFileStore.Options) is { } saved)
            {
                return state = new State
                {
                    Folder = saved.Folder,
                    Hashes = new(saved.Hashes, StringComparer.OrdinalIgnoreCase),
                    Deletions = new(saved.Deletions, StringComparer.OrdinalIgnoreCase),
                    Conflicts = saved.Conflicts,
                };
            }
        }
        catch (Exception e) when (e is JsonException || IsFileProblem(e))
        {
            // Without a baseline every difference is kept as a conflict copy, so nothing is lost.
        }

        return state = new State();
    }

    private void SaveState(State current) =>
        AtomicFile.Write(baselineFile, JsonSerializer.SerializeToUtf8Bytes(current, JsonFileStore.Options));
}

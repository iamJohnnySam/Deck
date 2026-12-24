using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Deck.Core.Storage;

namespace Deck.Core.Notes;

/// <summary>
/// Every note, in memory and in a file of its own. Used from one thread.
/// A change is in memory at once and on disk after <see cref="Flush"/>.
/// </summary>
public sealed class NoteStore
{
    private const string Folder = "notes";
    private readonly JsonFileStore store;
    private readonly SaveFolderSync sync;
    private readonly string dataRoot;
    private readonly TimeProvider clock;
    private readonly Dictionary<string, Note> notes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> unsaved = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each note's file as it was last read or written here. Anything else on disk came from another PC.</summary>
    private readonly Dictionary<string, string> onDisk = new(StringComparer.OrdinalIgnoreCase);

    public NoteStore(JsonFileStore store, SaveFolderSync sync, string dataRoot, TimeProvider clock)
    {
        (this.store, this.sync, this.dataRoot, this.clock) = (store, sync, dataRoot, clock);
        var folder = Path.Combine(dataRoot, Folder);
        if (!Directory.Exists(folder))
            return;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json").Where(SaveFolderSync.IsSettingsFile))
        {
            if (TryLoad(Path.GetFileNameWithoutExtension(file), out var note) && note is not null)
                notes[note.Id] = note;
        }
    }

    /// <summary>Raised with the id of a note that was added, changed or removed.</summary>
    public event Action<string>? Changed;

    /// <summary>Raised when a note changed in two places and the other version became a note of its own.</summary>
    public event Action? KeptBoth;

    /// <summary>Newest change first.</summary>
    public IReadOnlyList<Note> Live => [.. notes.Values.Where(n => n.DeletedAt is null).OrderByDescending(n => n.Changed)];

    public IReadOnlyList<Note> InBin => [.. notes.Values.Where(n => n.DeletedAt is not null).OrderByDescending(n => n.DeletedAt)];

    public bool HasUnsaved => unsaved.Count > 0;

    public Note? Find(string id) => notes.GetValueOrDefault(id);

    public Note Create(NoteKind kind, string colour)
    {
        var now = clock.GetUtcNow();
        return Add(new() { Kind = kind, Colour = colour, Created = now, Changed = now });
    }

    public void Update(string id, Func<Note, Note> change)
    {
        if (Find(id) is not { } note)
            return;
        var next = change(note);
        if (IsSame(next, note))
            return;
        Put(next with { Id = note.Id, Changed = clock.GetUtcNow() });
    }

    /// <summary>Saves every change. Returns what went wrong, if anything did; those notes stay unsaved and are tried again next time.</summary>
    public string? Flush()
    {
        string? problem = null;
        foreach (var id in unsaved.ToList())
        {
            try
            {
                SaveOne(id);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problem = e.Message;
            }
        }

        return problem;
    }

    public void Bin(string id) => Update(id, n => n with { DeletedAt = n.DeletedAt ?? clock.GetUtcNow() });

    public void Restore(string id) => Update(id, n => n with { DeletedAt = null });

    public void DeleteForever(string id)
    {
        if (!notes.ContainsKey(id))
            return;
        sync.Delete(FileOf(id));
        Remove(id);
    }

    /// <summary>Clears what has been in the bin for longer than this.</summary>
    public void Purge(int days)
    {
        foreach (var note in InBin.Where(n => clock.GetUtcNow() - n.DeletedAt > TimeSpan.FromDays(days)))
            DeleteForever(note.Id);
    }

    /// <summary>Takes in the notes that a sync has replaced or removed.</summary>
    public void Reload(IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            if (file.Split('/') is not [Folder, var name])
                continue;
            var id = Path.GetFileNameWithoutExtension(name);
            if (!TryLoad(id, out var arrived))
                continue;    // In use just now. Its old text here cannot overwrite it, because saving compares first.
            var isThere = File.Exists(Path.Combine(dataRoot, file));
            if (unsaved.Contains(id))
            {
                // It was being edited here, so the edit stays and what arrived becomes a note beside it.
                try
                {
                    if (arrived is not null)
                        AddOtherVersion(id, onDisk[id], arrived);
                    else if (isThere)
                        MoveAside(id);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Both are in memory and still count as unsaved, so the next save tries again.
                }
            }
            else if (arrived is not null)
            {
                notes[id] = arrived;
                Changed?.Invoke(id);
            }
            else if (notes.ContainsKey(id))
            {
                Remove(id);
            }
        }
    }

    /// <summary>Turns the copies a sync set aside into notes, so that they are seen. Returns the names of those it could not read.</summary>
    public IReadOnlyList<string> Adopt()
    {
        List<string> unread = [];
        foreach (var copy in sync.PendingConflicts)
        {
            // The rest belong to settings. Those stay in the save folder.
            var isNote = Path.GetFileName(Path.GetDirectoryName(copy)) == Folder;
            try
            {
                if (isNote && File.Exists(copy))
                {
                    var text = File.ReadAllText(copy);
                    if (Read(text) is { } note)
                        AddOtherVersion(Path.GetFileName(copy).Split('.')[0], text, note);
                    else
                        unread.Add(Path.GetFileName(copy));
                }
                else if (isNote && !Directory.Exists(Path.GetDirectoryName(copy)))
                {
                    continue;    // The save folder is away. Try again when it is back.
                }

                sync.ConflictDone(copy);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Still on the list for next time.
            }
        }

        return unread;
    }

    /// <summary>Notes that hold every word.</summary>
    public static IReadOnlyList<Note> Search(IEnumerable<Note> notes, string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return [.. notes.Where(n => words.All(w => n.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase)
            || n.Repository.Contains(w, StringComparison.CurrentCultureIgnoreCase)
            || n.PlainText.Contains(w, StringComparison.CurrentCultureIgnoreCase)))];
    }

    private static string FileOf(string id) => $"{Folder}/{id}.json";

    private static bool IsSame(Note a, Note b)
    {
        static string Text(Note n) => JsonSerializer.Serialize(n with { Changed = default }, JsonFileStore.Options);
        return Text(a) == Text(b);
    }

    /// <summary>
    /// Saves the other version of a note as a note of its own, at once. Its id comes from its content, so doing this twice makes one note.
    /// Skipped when only its looks or a reminder's state differ, so that answering a reminder on two PCs does not double it.
    /// </summary>
    private void AddOtherVersion(string id, string text, Note note)
    {
        static Note Content(Note n) => new() { Title = n.Title, Text = n.Text, Items = n.Items, Start = n.Start, Repeat = n.Repeat, Repository = n.Repository, Draft = n.Draft };
        if (note.DeletedAt is not null || (Find(id) is { DeletedAt: null } kept && IsSame(Content(note), Content(kept))))
            return;
        var otherId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id + text)))[..32].ToLowerInvariant();
        if (notes.ContainsKey(otherId))
        {
            if (unsaved.Contains(otherId))
                SaveOne(otherId);
            return;
        }

        Put(note with { Id = otherId, Title = $"{note.Name} (other version)" });
        SaveOne(otherId);
        KeptBoth?.Invoke();
    }

    /// <summary>Gives the text here a new id, because its file now holds something this version of Deck cannot read.</summary>
    private void MoveAside(string id)
    {
        var note = notes[id];
        Remove(id);
        SaveOne(Add(note).Id);
    }

    private void SaveOne(string id)
    {
        lock (store.Gate)
        {
            // A sync may have replaced the file since it was last read here.
            var path = Path.Combine(dataRoot, FileOf(id));
            if (File.Exists(path) && AtomicFile.WaitWhileInUse(() => File.ReadAllText(path)) is var text && text != onDisk.GetValueOrDefault(id))
            {
                if (Read(text) is { } other)
                {
                    AddOtherVersion(id, text, other);
                }
                else if (SaveFolderSync.IsJson(Encoding.UTF8.GetBytes(text)))
                {
                    MoveAside(id);
                    return;
                }
            }

            store.Save(FileOf(id), notes[id]);
            onDisk[id] = JsonSerializer.Serialize(notes[id], JsonFileStore.Options);
            unsaved.Remove(id);
        }
    }

    private Note Add(Note note)
    {
        note = note with { Id = Guid.NewGuid().ToString("N") };
        Put(note);
        return note;
    }

    private void Put(Note note)
    {
        notes[note.Id] = note;
        unsaved.Add(note.Id);
        Changed?.Invoke(note.Id);
    }

    private void Remove(string id)
    {
        notes.Remove(id);
        unsaved.Remove(id);
        onDisk.Remove(id);
        Changed?.Invoke(id);
    }

    private static Note? Read(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<Note>(text, JsonFileStore.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>False when the file could not be opened. The note is null when there is none that this version of Deck understands.</summary>
    private bool TryLoad(string id, out Note? note)
    {
        note = null;
        try
        {
            var path = Path.Combine(dataRoot, FileOf(id));
            if (!File.Exists(path))
                return true;
            var text = AtomicFile.WaitWhileInUse(() => File.ReadAllText(path));
            note = Read(text) is { } read ? read with { Id = id } : null;
            if (note is not null)
                onDisk[id] = text;
            else if (!SaveFolderSync.IsJson(Encoding.UTF8.GetBytes(text)))
                store.Load<Note>(FileOf(id));    // Sets the damaged file aside. The next sync brings back the save folder's copy.
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

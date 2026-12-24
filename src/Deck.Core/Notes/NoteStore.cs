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

    public NoteStore(JsonFileStore store, SaveFolderSync sync, string dataRoot, TimeProvider clock)
    {
        (this.store, this.sync, this.dataRoot, this.clock) = (store, sync, dataRoot, clock);
        var folder = Path.Combine(dataRoot, Folder);
        if (!Directory.Exists(folder))
            return;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json").Where(SaveFolderSync.IsSettingsFile))
        {
            if (Load(Path.GetFileNameWithoutExtension(file)) is { } note)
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
                store.Save(FileOf(id), notes[id]);
                unsaved.Remove(id);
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
            var onDisk = File.Exists(Path.Combine(dataRoot, file)) ? Load(id) : null;
            if (unsaved.Contains(id))
            {
                // It was being edited here, so the edit stays and what arrived becomes a note beside it.
                if (onDisk is { DeletedAt: null })
                    AddOtherVersion(onDisk, notes[id]);
            }
            else if (onDisk is not null)
            {
                notes[id] = onDisk;
                Changed?.Invoke(id);
            }
            else if (notes.ContainsKey(id) && !File.Exists(Path.Combine(dataRoot, file)))
            {
                Remove(id);
            }
        }
    }

    /// <summary>Turns the copies a sync set aside into notes, so that they are seen. Returns the names of those it could not read.</summary>
    public IReadOnlyList<string> Adopt(IEnumerable<string> copies)
    {
        List<string> unread = [];
        foreach (var copy in copies.Where(c => Path.GetFileName(Path.GetDirectoryName(c)) == Folder))
        {
            try
            {
                if (JsonSerializer.Deserialize<Note>(File.ReadAllText(copy), JsonFileStore.Options) is { DeletedAt: null } note)
                    AddOtherVersion(note, Find(Path.GetFileName(copy).Split('.')[0]));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                unread.Add(Path.GetFileName(copy));
            }
        }

        return unread;
    }

    /// <summary>Notes that hold every word.</summary>
    public static IReadOnlyList<Note> Search(IEnumerable<Note> notes, string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return [.. notes.Where(n => words.All(w => n.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase)
            || n.PlainText.Contains(w, StringComparison.CurrentCultureIgnoreCase)))];
    }

    private static string FileOf(string id) => $"{Folder}/{id}.json";

    private static bool IsSame(Note a, Note b)
    {
        static string Text(Note n) => JsonSerializer.Serialize(n with { Changed = default }, JsonFileStore.Options);
        return Text(a) == Text(b);
    }

    /// <summary>Skipped when only its looks or a reminder's state differ, so that answering a reminder on two PCs does not double it.</summary>
    private void AddOtherVersion(Note note, Note? kept)
    {
        static Note Content(Note n) => new() { Title = n.Title, Text = n.Text, Items = n.Items, Start = n.Start, Repeat = n.Repeat };
        if (kept is { DeletedAt: null } && IsSame(Content(note), Content(kept)))
            return;
        Add(note with { Title = $"{note.Name} (other version)" });
        KeptBoth?.Invoke();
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
        Changed?.Invoke(id);
    }

    private Note? Load(string id)
    {
        try
        {
            var text = AtomicFile.WaitWhileInUse(() => File.ReadAllText(Path.Combine(dataRoot, FileOf(id))));
            try
            {
                return JsonSerializer.Deserialize<Note>(text, JsonFileStore.Options) is { } note ? note with { Id = id } : null;
            }
            catch (JsonException) when (SaveFolderSync.IsJson(System.Text.Encoding.UTF8.GetBytes(text)))
            {
                // Complete, but not something this version understands. A newer Deck may have written it.
                return null;
            }
            catch (JsonException)
            {
                // Sets the damaged file aside, and the next sync brings back the save folder's copy.
                store.Load<Note>(FileOf(id));
                return null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

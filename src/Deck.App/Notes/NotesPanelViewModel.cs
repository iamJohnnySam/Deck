using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.Core.Notes;

namespace Deck.App.Notes;

/// <summary>One line in the list of notes.</summary>
public sealed record NoteRow(string Id, string Name, string Detail, string Colour, bool IsOpen, bool IsInBin, bool IsAsking = false);

/// <summary>The panel: search, new notes, the list and the bin.</summary>
public sealed partial class NotesPanelViewModel : ObservableObject, IDisposable
{
    private readonly NotesApp app;
    private string? asking;

    public NotesPanelViewModel(NotesApp app)
    {
        this.app = app;
        app.Changed += Refresh;
        Refresh();
    }

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BinText))]
    public partial bool ShowsBin { get; set; }

    /// <summary>Only rows that differ are changed, so that the others keep keyboard focus and stay known to screen readers.</summary>
    public ObservableCollection<NoteRow> Rows { get; } = [];

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    public string BinText => ShowsBin ? "Back to notes" : $"Bin ({app.Store.InBin.Count})";

    public void Dispose() => app.Changed -= Refresh;

    partial void OnSearchChanged(string value) => Refresh();
    partial void OnShowsBinChanged(bool value)
    {
        asking = null;
        Refresh();
    }

    [RelayCommand]
    private void New(string kind) => app.New(Enum.Parse<NoteKind>(kind));

    /// <summary>Opens a note, or takes it back out of the bin.</summary>
    [RelayCommand]
    private void Use(NoteRow row)
    {
        if (row.IsInBin)
            app.Restore(row.Id);
        else
            app.Open(row.Id, true);
    }

    /// <summary>To the bin. From the bin for good, but only when asked twice.</summary>
    [RelayCommand]
    private void Delete(NoteRow row)
    {
        if (!row.IsInBin)
        {
            app.Bin(row.Id);
        }
        else if (asking == row.Id)
        {
            app.Store.DeleteForever(row.Id);
        }
        else
        {
            asking = row.Id;
            Refresh();
        }
    }

    [RelayCommand]
    private void ToggleBin() => ShowsBin = !ShowsBin;

    private void Refresh()
    {
        var found = NoteStore.Search(ShowsBin ? app.Store.InBin : app.Store.Live, Search);
        var rows = found.Select(n => new NoteRow(n.Id, n.Name, Detail(n), n.Colour, app.IsOpen(n.Id), ShowsBin, ShowsBin && asking == n.Id)).ToList();
        Show(rows);
        Message = rows.Count > 0 ? "" : Search.Trim().Length > 0 ? "No note has these words." : ShowsBin ? "The bin is empty." : "No notes yet. Make one above.";
        OnPropertyChanged(nameof(BinText));
    }

    private void Show(List<NoteRow> wanted)
    {
        foreach (var gone in Rows.Where(r => wanted.All(w => w.Id != r.Id)).ToList())
            Rows.Remove(gone);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = i;
            while (at < Rows.Count && Rows[at].Id != wanted[i].Id)
                at++;
            if (at == Rows.Count)
                Rows.Insert(i, wanted[i]);
            else if (at != i)
                Rows.Move(at, i);
            if (Rows[i] != wanted[i])
                Rows[i] = wanted[i];
        }
    }

    private static string Detail(Note note) => note switch
    {
        { DeletedAt: { } at } => $"Deleted {at.ToLocalTime():d}",
        { Kind: NoteKind.Checklist } => $"{note.Items.Count(i => i.IsDone)} of {note.Items.Count} done",
        { Kind: NoteKind.GitHub, Repository.Length: > 0 } => note.Title.Length > 0 ? $"Issues in {note.Repository}" : "GitHub issues",
        { Kind: NoteKind.Reminder, IsDone: true } => "Done",
        { Kind: NoteKind.Reminder, Due: { } due } => $"{due:g}",
        _ => $"Changed {note.Changed.ToLocalTime():g}",
    };
}

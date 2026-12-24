using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.Core.Notes;

namespace Deck.App.Notes;

public sealed partial class CheckItemViewModel(NoteViewModel owner, CheckItem item) : ObservableObject
{
    [ObservableProperty]
    public partial string Text { get; set; } = item.Text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    public partial bool IsDone { get; set; } = item.IsDone;

    public bool IsShown => !(IsDone && owner.HideDone);

    public void ShowAgain() => OnPropertyChanged(nameof(IsShown));

    partial void OnTextChanged(string value) => owner.SaveItems();
    partial void OnIsDoneChanged(bool value) => owner.SaveItems();
}

/// <summary>One note as its window shows it. Every change goes to the store at once.</summary>
public sealed partial class NoteViewModel : ObservableObject
{
    private static readonly (Repeat Repeat, string Label)[] RepeatLabels =
    [
        (Repeat.Never, "Does not repeat"), (Repeat.Daily, "Every day"), (Repeat.Weekdays, "Monday to Friday"),
        (Repeat.Weekly, "Every week"), (Repeat.Monthly, "Every month"), (Repeat.Yearly, "Every year"),
    ];

    private readonly NoteStore store;
    private readonly TimeProvider clock;
    private bool isSaving;
    private bool isFilling;
    private string? refusedTime;

    public NoteViewModel(NoteStore store, string id, TimeProvider clock)
    {
        (this.store, this.clock, Note) = (store, clock, store.Find(id)!);
        FillItems();
    }

    /// <summary>True for a reminder that is due and not answered.</summary>
    [ObservableProperty]
    public partial bool IsWaiting { get; set; }

    internal NoteStore Store => store;
    public Note Note { get; private set; }
    public string Id => Note.Id;
    public bool IsChecklist => Note.Kind == NoteKind.Checklist;
    public bool IsGitHub => Note.Kind == NoteKind.GitHub;
    public GitHubNoteViewModel? GitHub { get; set; }
    public string TitleHint => Note.Repository.Length > 0 ? Note.Repository : "Title";
    public bool IsReminder => Note.Kind == NoteKind.Reminder;
    public ObservableCollection<CheckItemViewModel> Items { get; } = [];
    public IReadOnlyList<string> Repeats { get; } = [.. RepeatLabels.Select(r => r.Label)];

    /// <summary>The note was changed somewhere else, so its text must be shown again.</summary>
    public event Action? Replaced;

    public string Title
    {
        get => Note.Title;
        set => Save(n => n with { Title = value });
    }

    public string Colour
    {
        get => Note.Colour;
        set => Save(n => n with { Colour = value });
    }

    public bool HideDone
    {
        get => Note.HideDone;
        set
        {
            Save(n => n with { HideDone = value });
            foreach (var item in Items)
                item.ShowAgain();
        }
    }

    public IReadOnlyList<TextLine> Text
    {
        get => Note.Text;
        set => Save(n => n with { Text = [.. value] });
    }

    public DateTime? DueDate
    {
        get => Note.Due?.Date;
        set
        {
            if (value is { } date && date.Date != Note.Due?.Date)
                SetDue(date.Date + (Note.Due?.TimeOfDay ?? default), Note.Repeat);
        }
    }

    /// <summary>Accepts what people type for a time. Anything else stays visible with a message.</summary>
    public string DueTime
    {
        get => refusedTime ?? Note.Due?.ToString("t", CultureInfo.CurrentCulture) ?? "";
        set
        {
            if (DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out var time) && time.Date == default)
            {
                refusedTime = null;
                if (Note.Due is null)
                    SetDue(clock.GetLocalNow().Date + time.TimeOfDay, Note.Repeat);
                else if (time.ToString("t", CultureInfo.CurrentCulture) != Note.Due.Value.ToString("t", CultureInfo.CurrentCulture))
                    ChangeDue(n => Reminders.SetTime(n, time.TimeOfDay));
            }
            else
            {
                refusedTime = value;
            }

            OnPropertyChanged(nameof(DueTime));
            OnPropertyChanged(nameof(TimeError));
        }
    }

    public string TimeError => refusedTime is null ? "" : "Enter a time, such as 9:30.";

    public string RepeatLabel
    {
        get => RepeatLabels.First(r => r.Repeat == Note.Repeat).Label;
        set
        {
            if (Note.Due is { } due && RepeatLabels.FirstOrDefault(r => r.Label == value) is { Label: not null } chosen && chosen.Repeat != Note.Repeat)
                SetDue(due, chosen.Repeat);
        }
    }

    public string DueState => Note.IsDone ? "Done" : Note.SnoozedUntil is { } until ? $"Snoozed until {until.ToLocalTime():t}" : "";

    public void SaveItems()
    {
        if (!isFilling)
            Save(n => n with { Items = [.. Items.Select(i => new CheckItem(i.Text, i.IsDone))] });
    }

    /// <summary>Adds an empty line after this one, or at the end.</summary>
    public CheckItemViewModel AddItem(CheckItemViewModel? after = null)
    {
        var item = new CheckItemViewModel(this, new(""));
        Items.Insert(after is null ? Items.Count : Items.IndexOf(after) + 1, item);
        SaveItems();
        return item;
    }

    [RelayCommand]
    public void RemoveItem(CheckItemViewModel item)
    {
        Items.Remove(item);
        SaveItems();
    }

    /// <summary>Adds pasted lines after this one, without the empty ones. Returns the last.</summary>
    public CheckItemViewModel AddLines(CheckItemViewModel after, IEnumerable<string> lines)
    {
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var item = new CheckItemViewModel(this, new(line));
            Items.Insert(Items.IndexOf(after) + 1, item);
            after = item;
        }

        SaveItems();
        return after;
    }

    public void SaveGitHub(Func<Note, Note> change)
    {
        Save(change);
        OnPropertyChanged(nameof(TitleHint));
    }

    public void MoveItem(CheckItemViewModel item, int index)
    {
        var from = Items.IndexOf(item);
        index = Math.Clamp(index, 0, Items.Count - 1);
        if (from < 0 || from == index)
            return;
        Items.Move(from, index);
        SaveItems();
    }

    /// <summary>Call when the store says the note changed.</summary>
    public void Refresh()
    {
        if (store.Find(Id) is not { } next)
            return;
        Note = next;
        if (isSaving)
            return;
        refusedTime = null;
        FillItems();
        OnPropertyChanged(string.Empty);
        GitHub?.NoteChanged();
        Replaced?.Invoke();
    }

    private void SetDue(DateTime start, Repeat repeat) => ChangeDue(n => Reminders.Set(n, start, repeat));

    private void ChangeDue(Func<Note, Note> change)
    {
        Save(change);
        OnPropertyChanged(nameof(DueDate));
        OnPropertyChanged(nameof(DueTime));
        OnPropertyChanged(nameof(RepeatLabel));
        OnPropertyChanged(nameof(DueState));
    }

    private void Save(Func<Note, Note> change)
    {
        isSaving = true;
        try
        {
            store.Update(Id, change);
            Note = store.Find(Id) ?? Note;
        }
        finally
        {
            isSaving = false;
        }

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Colour));
        OnPropertyChanged(nameof(HideDone));
    }

    private void FillItems()
    {
        // Lines stay the same objects, so the one being typed in keeps the keyboard.
        isFilling = true;
        for (var i = 0; i < Note.Items.Count; i++)
        {
            if (i == Items.Count)
                Items.Add(new(this, Note.Items[i]));
            else
                (Items[i].Text, Items[i].IsDone) = (Note.Items[i].Text, Note.Items[i].IsDone);
        }

        while (Items.Count > Note.Items.Count)
            Items.RemoveAt(Items.Count - 1);
        foreach (var item in Items)
            item.ShowAgain();
        isFilling = false;
    }
}

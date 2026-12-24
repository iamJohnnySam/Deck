using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Notes;
using Deck.Core.Settings;
using Deck.Core.Storage;

namespace Deck.App.Notes;

/// <summary>A note on the desktop.</summary>
public interface INoteWindow
{
    NoteViewModel Model { get; }

    /// <summary>In physical pixels.</summary>
    PixelRect Bounds { get; }
    void Place(PixelRect place, bool onTop);
    void Show(bool takeFocus);

    /// <summary>Hands over text that is still being typed.</summary>
    void Commit();
    void Close();
}

public sealed record NoteServices(
    NoteStore Store,
    LiveSettings<NotesLayout> Layout,
    IMonitorService Monitors,
    IPointerService Pointer,
    TimeProvider Clock,
    GitHubFeeds GitHub,
    Action<string> OpenLink,
    Func<AppDescriptor, AppSettings> Settings,
    Func<NoteViewModel, NotesApp, INoteWindow> NewWindow,
    Action<string, string> Tell,
    Action<string, string> Warn);

/// <summary>Sticky notes: which are on the desktop, saving them, and reminding.</summary>
public sealed class NotesApp : IDeckApp
{
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(10);
    private readonly NoteServices services;
    // Longer than Windows takes to move windows off a monitor that went away and then say so.
    private static readonly TimeSpan MoveSettles = TimeSpan.FromSeconds(3);

    private sealed class OpenNote(INoteWindow window)
    {
        public INoteWindow Window => window;
        public PixelRect Placed { get; set; }
        public NotePlace? Before { get; set; }
        public DateTimeOffset MovedAt { get; set; }
    }

    private readonly Dictionary<string, OpenNote> open = [];
    private Dictionary<string, NotePlace> places;
    private bool placesUnsaved;
    private readonly HashSet<string> told = [];
    private DateTimeOffset nextPurge;
    private DateTimeOffset nextSave;
    private bool saveFailed;
    private bool keptBoth;
    private bool isOn;

    public NotesApp(NoteServices services)
    {
        this.services = services;
        Settings = services.Settings(Descriptor);
        places = services.Layout.Current.Notes;
        Store.Changed += OnStoreChanged;
        Store.KeptBoth += () => keptBoth = true;
        services.Monitors.Changed += PlaceAll;
    }

    public AppDescriptor Descriptor => Description;

    /// <summary>Shared, because the GitHub sign-in needs the settings before the notes exist.</summary>
    public static AppDescriptor Description { get; } = new("notes", "Sticky notes", AppKind.BuiltIn, "\uE70B",
        [new("note", "New note"), new("checklist", "New checklist"), new("reminder", "New reminder"), new("github", "New GitHub note"), new("show", "Show all notes"), new("hide", "Hide all notes")],
        [
            new("colour", "Colour of new notes", SettingType.Choice, SettingDefinition.Json("Yellow"), Choices: [.. NoteColours.All.Select(c => c.Name)]),
            new("font", "Font", SettingType.Choice, SettingDefinition.Json("Segoe UI"),
                Choices: ["Segoe UI", "Calibri", "Cambria", "Consolas", "Georgia", "Segoe Print", "Times New Roman", "Verdana"]),
            new("size", "Text size", SettingType.Number, SettingDefinition.Json(14), 8, 40),
            new("onTop", "New notes stay on top", SettingType.Toggle, SettingDefinition.Json(false)),
            new("days", "Days to keep deleted notes", SettingType.Number, SettingDefinition.Json(30), 1, 3650),
            new("snooze", "Snooze reminders for (minutes)", SettingType.Number, SettingDefinition.Json(10), 1, 1440),
            new("notice", "Send a Windows notification with a reminder", SettingType.Toggle, SettingDefinition.Json(true)),
            .. GitHubSignIn.Definitions(BuildInfo.GitHubClientId.Length > 0),
        ]);

    public NoteStore Store => services.Store;
    public AppSettings Settings { get; }

    /// <summary>Reminders waiting for an answer, oldest first.</summary>
    public IReadOnlyList<Note> Due { get; private set; } = [];

    /// <summary>A note, or whether it is on the desktop, changed.</summary>
    public event Action? Changed;
    public event Action? DueChanged;

    public TimeSpan SnoozeTime => TimeSpan.FromMinutes(Settings.Get<double>("snooze"));

    public object CreatePanel(AppSettings settings) => new NotesPanel(new NotesPanelViewModel(this));

    public void Invoke(string actionId)
    {
        switch (actionId)
        {
            case "note": New(NoteKind.Note); break;
            case "checklist": New(NoteKind.Checklist); break;
            case "reminder": New(NoteKind.Reminder); break;
            case "github": New(NoteKind.GitHub); break;
            case "show":
                foreach (var note in Store.Live)
                    Open(note.Id, false);
                break;
            case "hide":
                foreach (var id in open.Keys.ToList())
                    Hide(id);
                break;
        }
    }

    /// <summary>Puts the notes back on the desktop, or with false takes them off without forgetting which were there.</summary>
    public void Turn(bool on)
    {
        if (on == isOn)
            return;
        isOn = on;
        if (on)
        {
            foreach (var note in Store.Live.Where(n => PlaceOf(n.Id) is { IsOpen: true }).Reverse())
                Open(note.Id, false);
        }
        else
        {
            Save();
            foreach (var id in open.Keys.ToList())
                CloseWindow(id);
        }

        Tick();
    }

    public bool IsOpen(string id) => open.ContainsKey(id);

    public void New(NoteKind kind)
    {
        var note = Store.Create(kind, Settings.Get<string>("colour"));
        if (kind == NoteKind.Reminder)
        {
            var now = services.Clock.GetLocalNow().DateTime;
            Store.Update(note.Id, n => Reminders.Set(n, now.Date.AddHours(now.Hour + 1), Repeat.Never));
        }

        Open(note.Id, true);
    }

    public void Open(string id, bool takeFocus)
    {
        if (Store.Find(id) is not { DeletedAt: null })
            return;
        if (!open.TryGetValue(id, out var shown))
        {
            var model = new NoteViewModel(Store, id, services.Clock);
            if (model.IsGitHub)
                model.GitHub = new(model, services.GitHub, services.OpenLink);
            var window = services.NewWindow(model, this);
            var place = PlaceOf(id) ?? NewPlace(model.IsGitHub ? 1.3 : 1);
            window.Place(NotePlacement.Fit(place.Rect(), services.Monitors.Current), place.OnTop);
            open[id] = shown = new(window) { Placed = window.Bounds };
            window.Model.IsWaiting = Due.Any(n => n.Id == id);
            SetPlace(id, place with { IsOpen = true });
            Changed?.Invoke();
        }

        shown.Window.Show(takeFocus);
    }

    /// <summary>Takes a note off the desktop. It stays in the list, unless nothing was ever written in it.</summary>
    public void Hide(string id)
    {
        if (!open.ContainsKey(id))
            return;
        CommitWindow(id);
        CloseWindow(id);
        if (PlaceOf(id) is { } place)
            SetPlace(id, place with { IsOpen = false });
        if (Store.Find(id) is { IsEmpty: true, Kind: not NoteKind.Reminder })
            Store.DeleteForever(id);
        Changed?.Invoke();
    }

    public void Bin(string id)
    {
        CommitWindow(id);
        Store.Bin(id);
    }

    public void Restore(string id)
    {
        Store.Restore(id);
        Open(id, true);
    }

    public bool IsOnTop(string id) => PlaceOf(id)?.OnTop == true;

    public void SetOnTop(string id, bool onTop)
    {
        if (!open.TryGetValue(id, out var shown))
            return;
        CommitWindow(id);
        SetPlace(id, PlaceOf(id)! with { OnTop = onTop });
        shown.Window.Place(shown.Window.Bounds, onTop);
    }

    public void Done(string id) => Answer(id, n => Reminders.Done(n, services.Clock.GetLocalNow()));

    public void Snooze(string id) => SnoozeUntil(id, services.Clock.GetLocalNow() + SnoozeTime);

    public void SnoozeUntilTomorrow(string id)
    {
        var tomorrow = services.Clock.GetLocalNow().Date.AddDays(1).AddHours(9);
        SnoozeUntil(id, new(tomorrow, services.Clock.LocalTimeZone.GetUtcOffset(tomorrow)));
    }

    /// <summary>Call once a second. Saves what changed and looks for reminders that are due.</summary>
    public void Tick()
    {
        var now = services.Clock.GetLocalNow();
        CommitAll();
        foreach (var shown in open.Values.ToList())
            shown.Window.Model.GitHub?.Tick();
        if (placesUnsaved)
            SavePlaces();
        if (Store.HasUnsaved && now >= nextSave)
            Write(now);
        FindDue(now);
    }

    /// <summary>Saves everything now, with text still being typed. Returns what went wrong, if anything did.</summary>
    public string? Save()
    {
        CommitAll();
        return Store.Flush();
    }

    public void AfterSync(SyncReport report)
    {
        // Text still being typed must count as a change here before the other PC's version is taken in.
        CommitAll();
        keptBoth = false;
        Store.Reload(report.UpdatedLocally);
        var unread = Store.Adopt();
        // Only now is it certain that no other PC has taken a note back out of the bin.
        var now = services.Clock.GetLocalNow();
        if (report.State == SyncState.UpToDate && now >= nextPurge)
        {
            nextPurge = now.AddHours(6);
            Store.Purge((int)Settings.Get<double>("days"));
        }

        if (unread.Count > 0)
            services.Warn("A note changed on two PCs", $"The other version is in the save folder as {unread[0]}.");
        else if (keptBoth)
            services.Tell("A note changed on two PCs", "Both versions were kept. The second is in the list of notes.");
    }

    private void Answer(string id, Func<Note, Note> change)
    {
        CommitWindow(id);
        Store.Update(id, change);
        FindDue(services.Clock.GetLocalNow());
    }

    private void SnoozeUntil(string id, DateTimeOffset until) => Answer(id, n => Reminders.Snooze(n, until));

    private void Write(DateTimeOffset now)
    {
        var problem = Store.Flush();
        if (problem is not null)
        {
            nextSave = now + RetryAfterFailure;
            if (!saveFailed)
                services.Warn("A note could not be saved", $"{problem} Deck keeps trying. Do not exit until it works.");
        }

        saveFailed = problem is not null;
    }

    private void FindDue(DateTimeOffset now)
    {
        IReadOnlyList<Note> due = isOn ? [.. Store.Live.Where(n => Reminders.IsDue(n, now)).OrderBy(n => n.Due)] : [];
        if (due.SequenceEqual(Due))
            return;
        Due = due;
        foreach (var (id, shown) in open)
            shown.Window.Model.IsWaiting = due.Any(n => n.Id == id);
        told.IntersectWith(due.Select(n => n.Id));
        foreach (var note in due.Where(n => told.Add(n.Id)))
        {
            if (Settings.Get<bool>("notice"))
                services.Tell(note.Name, $"Reminder for {note.Due:g}");
        }

        DueChanged?.Invoke();
    }

    private void OnStoreChanged(string id)
    {
        if (open.TryGetValue(id, out var shown))
        {
            if (Store.Find(id) is { DeletedAt: null })
                shown.Window.Model.Refresh();
            else
                CloseWindow(id);
        }

        if (Store.Find(id) is null && PlaceOf(id) is not null)
        {
            places = new(places.Where(p => p.Key != id));
            SavePlaces();
        }

        Changed?.Invoke();
    }

    private void CloseWindow(string id)
    {
        if (!open.Remove(id, out var shown))
            return;
        shown.Window.Model.GitHub?.Dispose();
        shown.Window.Close();
    }

    private void CommitAll()
    {
        foreach (var id in open.Keys.ToList())
            CommitWindow(id);
    }

    private void CommitWindow(string id)
    {
        if (!open.TryGetValue(id, out var shown))
            return;
        shown.Window.Commit();
        // A note that was moved only because its screen is missing keeps its real place.
        var bounds = shown.Window.Bounds;
        if (bounds == shown.Placed || bounds.Width <= 0)
            return;
        (shown.Placed, shown.Before, shown.MovedAt) = (bounds, PlaceOf(id), services.Clock.GetLocalNow());
        SetPlace(id, PlaceOf(id)! with { X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height });
    }

    private void PlaceAll()
    {
        foreach (var (id, shown) in open.ToList())
        {
            // Windows moves notes off a monitor that goes away, and that is not where the user put them.
            shown.Window.Commit();
            if (shown.Before is { } before && services.Clock.GetLocalNow() - shown.MovedAt < MoveSettles
                && !IsReachable(before.Rect()) && IsReachable(PlaceOf(id)!.Rect()))
                SetPlace(id, PlaceOf(id)! with { X = before.X, Y = before.Y, Width = before.Width, Height = before.Height });
            shown.Before = null;
            var place = PlaceOf(id)!;
            shown.Window.Place(NotePlacement.Fit(place.Rect(), services.Monitors.Current), place.OnTop);
            shown.Placed = shown.Window.Bounds;
        }
    }

    private bool IsReachable(PixelRect place) => NotePlacement.Fit(place, services.Monitors.Current) == place;

    private NotePlace? PlaceOf(string id) => places.GetValueOrDefault(id);

    private void SetPlace(string id, NotePlace place)
    {
        if (PlaceOf(id) == place)
            return;
        places = new(places) { [id] = place };
        SavePlaces();
    }

    /// <summary>Where notes sit matters less than the notes, so a failure here never stops anything. The next tick tries again.</summary>
    private void SavePlaces()
    {
        try
        {
            services.Layout.Update(l => l with { Notes = places });
            placesUnsaved = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            placesUnsaved = true;
        }
    }

    /// <summary>In the middle of the screen in use, a step away from any note already there.</summary>
    private NotePlace NewPlace(double scale)
    {
        var monitors = services.Monitors.Current;
        var monitor = monitors.FirstOrDefault(m => m.Bounds.Contains(services.Pointer.Position)) ?? monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        var (size, step, area) = ((int)(280 * scale * monitor.Scale), (int)(32 * monitor.Scale), monitor.WorkArea);
        var (x, y) = (area.X + (area.Width - size) / 2, area.Y + (area.Height - size) / 3);
        for (var i = 0; i < 12 && open.Values.Any(o => Math.Abs(o.Window.Bounds.X - x) < step / 2 && Math.Abs(o.Window.Bounds.Y - y) < step / 2); i++)
            (x, y) = (x + step, y + step);
        return new(x, y, size, size, OnTop: Settings.Get<bool>("onTop"));
    }
}

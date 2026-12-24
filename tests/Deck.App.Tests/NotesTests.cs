using System.Windows;
using System.Windows.Documents;
using Deck.App.Notes;
using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Notes;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class NotesAppTests : IDisposable
{
    private sealed class Screens : IMonitorService
    {
        public static readonly MonitorInfo Main = new("A", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1, true);
        public static readonly MonitorInfo Second = new("B", new(1920, 0, 1920, 1080), new(1920, 0, 1920, 1080), 1, false);
        public IReadOnlyList<MonitorInfo> Current { get; private set; } = [Main, Second];
        public event Action? Changed;
        public void Set(params MonitorInfo[] now) { Current = now; Changed?.Invoke(); }
    }

    private sealed class Pointer : IPointerService
    {
        public PixelPoint Position => new(500, 500);
        public bool AnyButtonDown => false;
    }

    private sealed class FakeNote(NoteViewModel model) : INoteWindow
    {
        public NoteViewModel Model => model;
        public PixelRect Bounds { get; set; }
        public bool OnTop { get; private set; }
        public bool Focused { get; private set; }
        public bool Closed { get; private set; }
        public string? Typing { get; set; }
        public void Place(PixelRect place, bool onTop) => (Bounds, OnTop) = (place, onTop);
        public void Show(bool takeFocus) => Focused = takeFocus;
        public void Commit()
        {
            if (Typing is { } text)
                Model.Text = [new([new(text)])];
            Typing = null;
        }

        public void Close() => Closed = true;
    }

    private readonly TempFolder folder = new();
    private readonly ManualClock clock = new() { Now = new(2026, 1, 2, 10, 0, 0, TimeSpan.Zero) };
    private readonly Screens screens = new();
    private readonly List<string> told = [];
    private readonly List<string> warned = [];
    private Dictionary<string, FakeNote> windows = [];
    private NotesApp app;

    public NotesAppTests() => app = Start();

    public void Dispose() => folder.Dispose();

    private NotesApp Start()
    {
        windows = [];
        var store = new JsonFileStore(folder["data"], clock);
        var sync = new SaveFolderSync(folder["data"], folder["baseline.json"], clock, store);
        var registry = new AppSettingsRegistry(store, new JsonFileStore(folder["local"], clock));
        var created = new NotesApp(new(
            new NoteStore(store, sync, folder["data"], clock),
            new(new JsonFileStore(folder.Path, clock), "notes-layout.json"),
            screens, new Pointer(), clock,
            new(new(new System.Net.Http.HttpClient(), _ => Task.FromResult<string?>(null), clock), new(registry.For(NotesApp.Description), _ => Task.FromResult<string?>(null)), folder["github"], clock, () => TimeSpan.FromMinutes(5)),
            _ => { }, registry.For,
            (model, _) => windows[model.Id] = new FakeNote(model),
            (title, _) => told.Add(title), (title, _) => warned.Add(title)));
        created.Turn(true);
        return created;
    }

    [Fact]
    public void A_GitHub_note_starts_large_enough_for_its_form_and_disappears_if_never_used()
    {
        app.Invoke("note");
        app.Invoke("github");
        var (id, window) = windows.Last();
        Assert.True(window.Bounds.Width > windows.Values.First().Bounds.Width);
        Assert.True(window.Bounds.Height >= window.Bounds.Width);
        app.Hide(id);
        Assert.Null(app.Store.Find(id));
    }

    private FakeNote New(string action = "note", string text = "hello")
    {
        app.Invoke(action);
        var window = windows.Values.Last();
        window.Typing = text;
        return window;
    }

    private void Set<T>(string key, T value) => Assert.True(app.Settings.TrySet(key, SettingDefinition.Json(value), out var error), error);

    [Fact]
    public void Text_being_typed_is_saved_within_a_tick_and_survives_a_crash()
    {
        var window = New();
        app.Tick();
        app = Start();
        Assert.Equal("hello", app.Store.Find(window.Model.Id)!.PlainText);
    }

    [Fact]
    public void Notes_come_back_where_they_were_without_taking_focus()
    {
        var window = New();
        Assert.True(window.Focused);
        window.Bounds = new(2000, 300, 400, 350);
        app.SetOnTop(window.Model.Id, true);
        app.Turn(false);
        Assert.True(window.Closed);
        app = Start();
        var back = Assert.Single(windows).Value;
        Assert.Equal((new PixelRect(2000, 300, 400, 350), true, false), (back.Bounds, back.OnTop, back.Focused));
    }

    [Fact]
    public void A_hidden_note_stays_in_the_list_and_hidden()
    {
        var id = New().Model.Id;
        app.Hide(id);
        Assert.True(windows[id].Closed);
        Assert.Equal("hello", Assert.Single(app.Store.Live).Name);
        app.Turn(false);
        app = Start();
        Assert.Empty(windows);
    }

    [Fact]
    public void An_empty_note_leaves_nothing_behind()
    {
        app.Invoke("checklist");
        app.Hide(windows.Keys.Single());
        Assert.Empty(app.Store.Live);
    }

    [Fact]
    public void A_missing_monitor_moves_a_note_only_until_it_returns()
    {
        var window = New();
        window.Bounds = new(2500, 300, 300, 300);
        app.Tick();
        screens.Set(Screens.Main);
        Assert.InRange(window.Bounds.X, 0, 1620);
        app.Tick();
        screens.Set(Screens.Main, Screens.Second);
        Assert.Equal(new PixelRect(2500, 300, 300, 300), window.Bounds);
    }

    [Fact]
    public void Windows_moving_a_note_off_a_lost_monitor_is_not_the_users_choice()
    {
        var window = New();
        window.Bounds = new(2500, 300, 300, 300);
        app.Tick();
        clock.Now = clock.Now.AddMinutes(1);
        window.Bounds = new(580, 300, 300, 300);
        app.Tick();
        screens.Set(Screens.Main);
        screens.Set(Screens.Main, Screens.Second);
        Assert.Equal(2500, window.Bounds.X);
        window.Bounds = new(600, 300, 300, 300);
        screens.Set(Screens.Main);
        screens.Set(Screens.Main, Screens.Second);
        Assert.Equal(2500, window.Bounds.X);
    }

    [Fact]
    public void Notes_open_and_save_when_their_places_cannot_be_saved()
    {
        app.Invoke("note");
        using (new FileStream(folder["notes-layout.json"], FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var window = New(text: "second");
            window.Bounds = new(10, 10, 300, 300);
            Assert.True(app.IsOpen(window.Model.Id));
            Assert.Null(app.Save());
        }

        app.Tick();
        app.Turn(false);
        app = Start();
        Assert.Contains(windows.Values, w => w.Bounds.X == 10);
    }

    [Fact]
    public void A_waiting_reminder_can_be_answered_from_its_note()
    {
        var model = New("reminder", "call").Model;
        Assert.False(model.IsWaiting);
        clock.Now = clock.Now.AddHours(2);
        app.Tick();
        Assert.True(model.IsWaiting);
        app.Done(model.Id);
        Assert.False(model.IsWaiting);
    }

    [Fact]
    public void An_unchanged_time_does_not_wake_a_finished_reminder()
    {
        var model = New("reminder", "call").Model;
        app.Done(model.Id);
        model.DueTime = model.DueTime;
        model.DueDate = model.DueDate;
        Assert.True(model.Note.IsDone);
    }

    [Fact]
    public void Several_pasted_lines_become_several_items()
    {
        var model = New("checklist").Model;
        var one = model.AddItem();
        one.Text = "one";
        model.AddItem().Text = "end";
        model.AddLines(one, ["two", "", "three"]);
        Assert.Equal(["one", "two", "three", "end"], model.Items.Select(i => i.Text));
        Assert.Equal(4, app.Store.Find(model.Id)!.Items.Count);
    }

    [Fact]
    public void A_change_from_elsewhere_keeps_the_same_checklist_lines()
    {
        var model = New("checklist").Model;
        var one = model.AddItem();
        one.Text = "one";
        app.Tick();
        var file = $"data/notes/{model.Id}.json";
        folder.Write(file, folder.Read(file).Replace("\"one\"", "\"uno\""));
        app.AfterSync(new(SyncState.UpToDate, [$"notes/{model.Id}.json"], [], null));
        Assert.Same(one, Assert.Single(model.Items));
        Assert.Equal("uno", one.Text);
        Assert.False(app.Store.HasUnsaved);
    }

    [Fact]
    public void Deleting_for_good_asks_first()
    {
        app.Bin(New().Model.Id);
        using var panel = new NotesPanelViewModel(app) { ShowsBin = true };
        panel.DeleteCommand.Execute(Assert.Single(panel.Rows));
        Assert.Single(app.Store.InBin);
        panel.DeleteCommand.Execute(Assert.Single(panel.Rows));
        Assert.Empty(app.Store.InBin);
    }

    [Fact]
    public void List_changes_only_the_rows_that_differ()
    {
        var ids = new[] { "one", "two", "three" }.Select(t => New(text: t).Model.Id).ToList();
        app.Tick();
        using var panel = new NotesPanelViewModel(app);
        var list = panel.Rows;
        var before = list.ToList();
        var closed = before[1];
        app.Bin(closed.Id);
        Assert.Same(list, panel.Rows);
        Assert.Equal(2, list.Count);
        Assert.All(list, row => Assert.Contains(before, b => ReferenceEquals(b, row)));

        app.Restore(closed.Id);
        Assert.Equal(ids.Order(), list.Select(r => r.Id).Order());
        Assert.Equal(2, list.Count(row => before.Any(b => ReferenceEquals(b, row))));
    }

    [Fact]
    public void Deleting_closes_the_window_and_restoring_opens_it()
    {
        var id = New().Model.Id;
        app.Bin(id);
        Assert.True(windows[id].Closed);
        Assert.Equal("hello", Assert.Single(app.Store.InBin).Name);
        app.Restore(id);
        Assert.False(windows[id].Closed);
        Assert.True(app.IsOpen(id));
    }

    [Fact]
    public void The_bin_is_emptied_after_the_chosen_days()
    {
        Set("days", 3);
        app.Bin(New().Model.Id);
        clock.Now = clock.Now.AddDays(2);
        app.AfterSync(new(SyncState.UpToDate, [], [], null));
        Assert.Single(app.Store.InBin);
        clock.Now = clock.Now.AddDays(2);
        app.Tick();
        app.AfterSync(new(SyncState.FolderUnavailable, [], [], null));
        Assert.Single(app.Store.InBin);
        app.AfterSync(new(SyncState.UpToDate, [], [], null));
        Assert.Empty(app.Store.InBin);
    }

    [Fact]
    public void A_reminder_is_told_once_and_again_after_snoozing()
    {
        var model = New("reminder", "call").Model;
        Assert.Equal(new DateTime(2026, 1, 2, 11, 0, 0), model.Note.Due);
        app.Tick();
        Assert.Empty(app.Due);
        clock.Now = clock.Now.AddHours(1);
        app.Tick();
        app.Tick();
        Assert.Equal("call", Assert.Single(app.Due).Name);
        Assert.Equal(["call"], told);
        app.Snooze(model.Id);
        Assert.Empty(app.Due);
        clock.Now = clock.Now.AddMinutes(10);
        app.Tick();
        Assert.Equal(["call", "call"], told);
        app.Done(model.Id);
        Assert.Empty(app.Due);
        Assert.Equal("Done", model.DueState);
    }

    [Fact]
    public void Several_missed_reminders_all_wait_after_a_restart()
    {
        New("reminder", "one");
        New("reminder", "two");
        app.Turn(false);
        clock.Now = clock.Now.AddDays(20);
        app = Start();
        Assert.Equal(["one", "two"], app.Due.Select(n => n.Name).Order());
    }

    [Fact]
    public void Turned_off_shows_nothing_and_reminds_nobody()
    {
        New("reminder", "call");
        app.Turn(false);
        clock.Now = clock.Now.AddDays(1);
        app.Tick();
        Assert.Empty(app.Due);
        Assert.Empty(told);
        app.Turn(true);
        Assert.Single(app.Due);
        Assert.Contains(windows.Values, w => !w.Closed);
    }

    [Fact]
    public void A_note_that_cannot_be_saved_is_said_once_and_kept_trying()
    {
        var window = New();
        app.Tick();
        window.Typing = "changed";
        using (new FileStream(folder[$"data/notes/{window.Model.Id}.json"], FileMode.Open, FileAccess.Read, FileShare.None))
        {
            app.Tick();
            clock.Now = clock.Now.AddSeconds(11);
            app.Tick();
            Assert.NotNull(app.Save());
        }

        Assert.Single(warned);
        clock.Now = clock.Now.AddSeconds(11);
        app.Tick();
        Assert.Null(app.Save());
        app = Start();
        Assert.Equal("changed", app.Store.Live.Single().PlainText);
    }

    [Fact]
    public void A_time_can_be_typed_and_a_wrong_one_is_explained()
    {
        var model = New("reminder").Model;
        model.DueTime = "15:45";
        Assert.Equal(new DateTime(2026, 1, 2, 15, 45, 0), model.Note.Due);
        model.DueTime = "banana";
        Assert.NotEqual("", model.TimeError);
        Assert.Equal("banana", model.DueTime);
        Assert.Equal(new DateTime(2026, 1, 2, 15, 45, 0), model.Note.Due);
        model.DueDate = new(2026, 2, 3);
        model.RepeatLabel = "Every week";
        Assert.Equal((new DateTime(2026, 2, 3, 15, 45, 0), Repeat.Weekly), (model.Note.Start!.Value, model.Note.Repeat));
    }

    [Fact]
    public void Checklist_lines_are_added_moved_ticked_and_hidden()
    {
        var model = New("checklist").Model;
        var one = model.AddItem();
        one.Text = "one";
        var three = model.AddItem();
        three.Text = "three";
        model.AddItem(one).Text = "two";
        model.MoveItem(three, 0);
        three.IsDone = true;
        model.HideDone = true;
        Assert.False(three.IsShown);
        Assert.True(one.IsShown);
        Assert.Equal([new("three", true), new("one"), new("two")], app.Store.Find(model.Id)!.Items);
        model.RemoveItem(one);
        Assert.Equal(2, app.Store.Find(model.Id)!.Items.Count);
    }

    [Fact]
    public void The_panel_lists_searches_and_shows_the_bin()
    {
        New(text: "alpha");
        app.Tick();
        var beta = New(text: "beta").Model.Id;
        app.Tick();
        using var panel = new NotesPanelViewModel(app);
        Assert.Equal(2, panel.Rows.Count);
        panel.Search = "alp";
        Assert.Equal("alpha", Assert.Single(panel.Rows).Name);
        panel.Search = "zzz";
        Assert.NotEqual("", panel.Message);
        panel.Search = "";
        panel.DeleteCommand.Execute(panel.Rows.Single(r => r.Id == beta));
        Assert.Equal("Bin (1)", panel.BinText);
        panel.ToggleBinCommand.Execute(null);
        panel.UseCommand.Execute(Assert.Single(panel.Rows));
        Assert.True(app.IsOpen(beta));
    }

    [Fact]
    public void A_change_from_elsewhere_updates_an_open_note_and_keeps_typing()
    {
        var window = New();
        app.Tick();
        var id = window.Model.Id;
        folder.Write($"data/notes/{id}.json", folder.Read($"data/notes/{id}.json").Replace("hello", "from there"));
        app.AfterSync(new(SyncState.UpToDate, [$"notes/{id}.json"], [], null));
        Assert.Equal("from there", window.Model.Note.PlainText);
        window.Typing = "typing";
        folder.Write($"data/notes/{id}.json", folder.Read($"data/notes/{id}.json").Replace("from there", "again"));
        app.AfterSync(new(SyncState.UpToDate, [$"notes/{id}.json"], [], null));
        Assert.Equal("typing", window.Model.Note.PlainText);
        Assert.Equal(["again", "typing"], app.Store.Live.Select(n => n.PlainText).Order());
        Assert.Equal(["A note changed on two PCs"], told);
    }
}

public class NoteTextTests
{
    [Fact]
    public void Formatting_and_bullets_survive_editing()
    {
        List<TextLine> lines =
        [
            new([new("plain "), new("bold", Bold: true), new("all", true, true, true, true)]),
            new([]),
            new([new("one")], 1),
            new([new("deeper\nsame bullet", Underline: true)], 2),
            new([new("two")], 1),
            new([new("end")]),
        ];
        var back = OnUiThread(() => NoteText.FromDocument(NoteText.ToDocument(lines)));
        Assert.Equal(lines.Select(Describe), back.Select(Describe));
    }

    [Fact]
    public void Nothing_typed_is_nothing_saved() => Assert.Empty(OnUiThread(() => NoteText.FromDocument(new FlowDocument(new Paragraph()))));

    [Fact]
    public void An_underline_around_other_formatting_is_kept()
    {
        var parts = OnUiThread(() => NoteText.FromDocument(new FlowDocument(new Paragraph(
            new Underline(new Bold(new Run("x"))) { })))).Single().Parts;
        Assert.Equal(new TextPart("x", Bold: true, Underline: true), Assert.Single(parts));
    }

    private static string Describe(TextLine line) => $"{line.Bullet}: {string.Join('|', line.Parts)}";

    private static T OnUiThread<T>(Func<T> work)
    {
        T result = default!;
        Exception? problem = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception e) { problem = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return problem is null ? result : throw problem;
    }
}

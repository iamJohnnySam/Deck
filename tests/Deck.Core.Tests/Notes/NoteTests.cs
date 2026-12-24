using System.Globalization;
using Deck.Core.Edge;
using Deck.Core.Notes;
using Deck.Core.Settings;
using Deck.Core.Storage;

namespace Deck.Core.Tests.Notes;

public sealed class NoteStoreTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly ManualClock clock = new();
    private readonly Pc a;
    private readonly Pc b;

    private sealed class Pc
    {
        private readonly string save;
        public Pc(TempFolder folder, string name, ManualClock clock)
        {
            save = folder["save"];
            Root = folder[name];
            Files = new(Root, clock);
            Sync = new(Root, folder[$"{name}-baseline.json"], clock, Files);
            Files.Damaged += Sync.Forget;
            Clock = clock;
            Notes = new(Files, Sync, Root, clock);
        }

        public string Root { get; }
        public ManualClock Clock { get; }
        public JsonFileStore Files { get; }
        public SaveFolderSync Sync { get; }
        public NoteStore Notes { get; set; }
        public void Restart() => Notes = new(Files, Sync, Root, Clock);

        public async Task<SyncReport> Run()
        {
            var report = await Sync.SyncAsync(save, TestContext.Current.CancellationToken);
            Notes.Reload(report.UpdatedLocally);
            Notes.Adopt();
            return report;
        }
    }

    public NoteStoreTests() => (a, b) = (new(folder, "a", clock), new(folder, "b", clock));

    public void Dispose() => folder.Dispose();

    private static List<TextLine> Words(string text) => [new([new(text)])];

    private static Note Write(Pc pc, string text)
    {
        var note = pc.Notes.Create(NoteKind.Note, "Yellow");
        pc.Notes.Update(note.Id, n => n with { Text = Words(text) });
        Assert.Null(pc.Notes.Flush());
        return pc.Notes.Find(note.Id)!;
    }

    // File times decide which side is newer, and both PCs share this one's real clock.
    private static void Age(Pc pc, Note note, int minutes) =>
        File.SetLastWriteTimeUtc(Path.Combine(pc.Root, "notes", $"{note.Id}.json"), DateTime.UtcNow.AddMinutes(-minutes));

    [Fact]
    public void Everything_in_a_note_survives_a_restart()
    {
        var id = a.Notes.Create(NoteKind.Reminder, "Blue").Id;
        a.Notes.Update(id, n => Reminders.Set(n with
        {
            Title = "Tïtle \"x\"",
            Text = [new([new("a", Bold: true), new("b\nc", Italic: true, Strike: true)], 2)],
            Items = [new("one", true)],
            HideDone = true,
        }, new(2026, 5, 6, 7, 8, 0), Repeat.Monthly));
        Assert.True(a.Notes.HasUnsaved);
        a.Notes.Flush();
        Assert.False(a.Notes.HasUnsaved);
        a.Restart();
        var note = a.Notes.Find(id)!;
        Assert.Equal(("Tïtle \"x\"", "Blue", NoteKind.Reminder, true, Repeat.Monthly), (note.Title, note.Colour, note.Kind, note.HideDone, note.Repeat));
        Assert.Equal(new DateTime(2026, 5, 6, 7, 8, 0), note.Due);
        Assert.Equal(2, note.Text.Single().Bullet);
        Assert.Equal([new("a", Bold: true), new("b\nc", Italic: true, Strike: true)], note.Text.Single().Parts);
        Assert.Equal([new("one", true)], note.Items);
    }

    [Fact]
    public void An_update_that_changes_nothing_is_not_saved()
    {
        var note = Write(a, "x");
        clock.Now = clock.Now.AddDays(1);
        a.Notes.Update(note.Id, n => n with { Text = Words("x") });
        Assert.False(a.Notes.HasUnsaved);
        Assert.Equal(note.Changed, a.Notes.Find(note.Id)!.Changed);
    }

    [Fact]
    public async Task Changed_on_two_pcs_keeps_both_as_notes()
    {
        var note = Write(a, "start");
        await a.Run();
        await b.Run();
        a.Notes.Update(note.Id, n => n with { Text = Words("from a") });
        a.Notes.Flush();
        Age(a, note, 5);
        b.Notes.Update(note.Id, n => n with { Text = Words("from b") });
        b.Notes.Flush();
        await a.Run();
        await b.Run();
        Assert.Equal(["from a", "from b"], b.Notes.Live.Select(n => n.PlainText).Order());
        Assert.Contains(b.Notes.Live, n => n.Name.Contains("other version"));
        b.Notes.Flush();
        await b.Run();
        await a.Run();
        Assert.Equal(2, a.Notes.Live.Count);
    }

    [Fact]
    public async Task Typing_while_a_newer_version_arrives_keeps_both()
    {
        var note = Write(a, "start");
        await a.Run();
        await b.Run();
        a.Notes.Update(note.Id, n => n with { Text = Words("from a") });
        a.Notes.Flush();
        await a.Run();
        b.Notes.Update(note.Id, n => n with { Text = Words("typing") });    // not saved yet
        await b.Run();
        Assert.Equal("typing", b.Notes.Find(note.Id)!.PlainText);
        Assert.Equal(["from a", "typing"], b.Notes.Live.Select(n => n.PlainText).Order());
        b.Notes.Flush();
        await b.Run();
        await a.Run();
        Assert.Equal(["from a", "typing"], a.Notes.Live.Select(n => n.PlainText).Order());
    }

    [Fact]
    public async Task Answering_a_reminder_on_two_pcs_does_not_double_it()
    {
        var note = Write(a, "call");
        a.Notes.Update(note.Id, n => Reminders.Set(n, new(2026, 1, 1, 9, 0, 0), Repeat.Daily));
        a.Notes.Flush();
        await a.Run();
        await b.Run();
        a.Notes.Update(note.Id, n => Reminders.Done(n, clock.Now));
        b.Notes.Update(note.Id, n => Reminders.Snooze(n, clock.Now.AddMinutes(10)));
        a.Notes.Flush();
        b.Notes.Flush();
        await a.Run();
        await b.Run();
        Assert.Single(b.Notes.Live);
    }

    [Fact]
    public async Task A_change_from_another_pc_is_shown()
    {
        var note = Write(a, "start");
        await a.Run();
        await b.Run();
        List<string> told = [];
        b.Notes.Changed += told.Add;
        a.Notes.Update(note.Id, n => n with { Text = Words("later") });
        a.Notes.Flush();
        await a.Run();
        await b.Run();
        Assert.Equal("later", b.Notes.Find(note.Id)!.PlainText);
        Assert.Equal([note.Id], told);
        Assert.Single(b.Notes.Live);
    }

    [Fact]
    public async Task The_bin_keeps_a_note_until_its_time_and_then_it_is_gone_everywhere()
    {
        var note = Write(a, "x");
        await a.Run();
        await b.Run();
        a.Notes.Bin(note.Id);
        a.Notes.Flush();
        Assert.Empty(a.Notes.Live);
        Assert.Single(a.Notes.InBin);
        await a.Run();
        await b.Run();
        Assert.Empty(b.Notes.Live);
        b.Notes.Restore(note.Id);
        Assert.Single(b.Notes.Live);
        b.Notes.Bin(note.Id);
        b.Notes.Flush();
        clock.Now = clock.Now.AddDays(29);
        b.Notes.Purge(30);
        Assert.Single(b.Notes.InBin);
        clock.Now = clock.Now.AddDays(2);
        b.Notes.Purge(30);
        Assert.Empty(b.Notes.InBin);
        Assert.False(File.Exists(Path.Combine(b.Root, "notes", $"{note.Id}.json")));
    }

    [Fact]
    public async Task Deleting_forever_reaches_the_other_pc()
    {
        clock.Now = DateTimeOffset.UtcNow.AddMinutes(1);
        var note = Write(a, "x");
        await a.Run();
        await b.Run();
        a.Notes.DeleteForever(note.Id);
        await a.Run();
        await b.Run();
        Assert.Null(b.Notes.Find(note.Id));
        b.Restart();
        Assert.Empty(b.Notes.Live);
    }

    [Fact]
    public async Task Emptying_the_bin_on_a_pc_that_was_off_keeps_what_was_restored_elsewhere()
    {
        var note = Write(a, "x");
        a.Notes.Bin(note.Id);
        a.Notes.Flush();
        await a.Run();
        await b.Run();
        b.Notes.Restore(note.Id);
        b.Notes.Update(note.Id, n => n with { Text = Words("weeks of work") });
        b.Notes.Flush();
        await b.Run();
        clock.Now = DateTimeOffset.UtcNow.AddDays(40);
        a.Notes.Purge(30);
        await a.Run();
        await b.Run();
        Assert.Equal("weeks of work", Assert.Single(b.Notes.Live).PlainText);
        Assert.Equal("weeks of work", Assert.Single(a.Notes.Live).PlainText);
    }

    [Fact]
    public async Task An_edit_not_yet_synced_outlives_a_deletion_elsewhere()
    {
        var note = Write(a, "x");
        await a.Run();
        await b.Run();
        b.Notes.Update(note.Id, n => n with { Text = Words("offline work") });
        b.Notes.Flush();
        clock.Now = DateTimeOffset.UtcNow.AddDays(1);
        a.Notes.DeleteForever(note.Id);
        await a.Run();
        await b.Run();
        Assert.Equal("offline work", Assert.Single(b.Notes.Live).PlainText);
    }

    [Fact]
    public async Task A_save_before_the_sync_is_heard_of_keeps_the_other_version()
    {
        var note = Write(a, "start");
        await a.Run();
        await b.Run();
        b.Notes.Update(note.Id, n => n with { Text = Words("from b") });
        b.Notes.Flush();
        await b.Run();
        var report = await a.Sync.SyncAsync(folder["save"], TestContext.Current.CancellationToken);
        a.Notes.Update(note.Id, n => n with { Text = Words("from a") });
        Assert.Null(a.Notes.Flush());
        a.Notes.Reload(report.UpdatedLocally);
        a.Notes.Adopt();
        a.Notes.Flush();
        Assert.Equal(["from a", "from b"], a.Notes.Live.Select(n => n.PlainText).Order());
        a.Restart();
        Assert.Equal(["from a", "from b"], a.Notes.Live.Select(n => n.PlainText).Order());
        await a.Run();
        await b.Run();
        Assert.Equal(["from a", "from b"], b.Notes.Live.Select(n => n.PlainText).Order());
    }

    [Fact]
    public async Task A_conflict_nobody_heard_of_is_shown_after_a_restart_and_only_once()
    {
        var note = Write(a, "start");
        await a.Run();
        await b.Run();
        a.Notes.Update(note.Id, n => n with { Text = Words("from a") });
        a.Notes.Flush();
        await a.Run();
        b.Notes.Update(note.Id, n => n with { Text = Words("from b") });
        b.Notes.Flush();
        await b.Sync.SyncAsync(folder["save"], TestContext.Current.CancellationToken);
        var again = new SaveFolderSync(b.Root, folder["b-baseline.json"], clock, b.Files);
        var restarted = new NoteStore(b.Files, again, b.Root, clock);
        restarted.Adopt();
        Assert.Equal(["from a", "from b"], restarted.Live.Select(n => n.PlainText).Order());
        restarted.DeleteForever(restarted.Live.Single(n => n.Title.Length > 0).Id);
        restarted.Adopt();
        Assert.Single(restarted.Live);
    }

    [Fact]
    public void A_note_rewritten_by_a_newer_deck_is_not_overwritten()
    {
        var note = Write(a, "mine");
        var file = $"a/notes/{note.Id}.json";
        folder.Write(file, """{ "kind": "Hologram", "title": "newer" }""");
        a.Notes.Update(note.Id, n => n with { Text = Words("mine, edited") });
        a.Notes.Flush();
        Assert.Contains("Hologram", folder.Read(file));
        Assert.Equal("mine, edited", Assert.Single(a.Notes.Live).PlainText);

        var second = Write(a, "second");
        folder.Write($"a/notes/{second.Id}.json", """{ "kind": "Hologram", "title": "newer" }""");
        a.Notes.Reload([$"notes/{second.Id}.json"]);
        Assert.Null(a.Notes.Find(second.Id));
        Assert.Contains("Hologram", folder.Read($"a/notes/{second.Id}.json"));
    }

    [Fact]
    public async Task A_note_deleted_before_it_was_ever_saved_does_not_stop_the_sync()
    {
        var note = a.Notes.Create(NoteKind.Note, "Yellow");
        a.Notes.DeleteForever(note.Id);
        Assert.Null((await a.Run()).Error);
    }

    [Fact]
    public void A_note_from_a_newer_deck_is_left_alone()
    {
        folder.Write("a/notes/future.json", """{ "kind": "Hologram", "title": "x" }""");
        folder.Write("a/notes/extra.json", """{ "kind": "Note", "title": "y", "sparkle": 7 }""");
        a.Restart();
        Assert.Null(a.Notes.Find("future"));
        Assert.True(folder.Has("a/notes/future.json"));
        a.Notes.Reload(["notes/future.json"]);
        Assert.True(folder.Has("a/notes/future.json"));
        a.Notes.Update("extra", n => n with { Title = "z" });
        a.Notes.Flush();
        Assert.Contains("sparkle", folder.Read("a/notes/extra.json"));
    }

    [Fact]
    public async Task A_damaged_note_comes_back_from_the_save_folder()
    {
        var note = Write(a, "precious");
        await a.Run();
        folder.Write($"a/notes/{note.Id}.json", "{ \"kind\": \"No");
        a.Restart();
        Assert.Null(a.Notes.Find(note.Id));
        await a.Run();
        Assert.Equal("precious", a.Notes.Find(note.Id)!.PlainText);
    }

    [Fact]
    public void A_failed_save_is_reported_and_tried_again()
    {
        var note = Write(a, "x");
        var path = Path.Combine(a.Root, "notes", $"{note.Id}.json");
        a.Notes.Update(note.Id, n => n with { Text = Words("y") });
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.NotNull(a.Notes.Flush());
        Assert.True(a.Notes.HasUnsaved);
        Assert.Null(a.Notes.Flush());
        a.Restart();
        Assert.Equal("y", a.Notes.Find(note.Id)!.PlainText);
    }

    [Fact]
    public async Task A_save_during_a_sync_is_never_overwritten()
    {
        // Two writers race over one note many times. Whatever a saved last must exist somewhere on a.
        var note = Write(a, "start");
        await a.Run();
        await b.Run();
        for (var i = 0; i < 40; i++)
        {
            b.Notes.Update(note.Id, n => n with { Text = Words($"b{i}") });
            b.Notes.Flush();
            await b.Run();
            var sync = a.Sync.SyncAsync(folder["save"], TestContext.Current.CancellationToken);
            Thread.SpinWait(i * 2000);
            a.Files.Save($"notes/{note.Id}.json", new Note { Text = Words($"a{i}") });
            await sync;
            var all = Directory.GetFiles(folder.Path, "*.json", SearchOption.AllDirectories).Select(File.ReadAllText);
            Assert.Contains(all, t => t.Contains($"\"a{i}\""));
            await a.Run();
        }
    }

    [Fact]
    public void Search_looks_at_titles_text_and_items()
    {
        Note[] notes = [new() { Title = "Shopping" }, new() { Text = Words("Buy MILK now") }, new() { Items = [new("milk")] }];
        Assert.Equal(2, NoteStore.Search(notes, "milk").Count);
        Assert.Single(NoteStore.Search(notes, "now milk"));
        Assert.Equal(3, NoteStore.Search(notes, " ").Count);
    }
}

public class ReminderTests
{
    private static DateTimeOffset At(string text) => new(DateTime.Parse(text, CultureInfo.InvariantCulture), TimeSpan.FromHours(8));
    private static Note From(string start, Repeat repeat) => Reminders.Set(new() { Kind = NoteKind.Reminder }, DateTime.Parse(start, CultureInfo.InvariantCulture), repeat);

    [Fact]
    public void Due_from_its_time_until_done_even_if_missed()
    {
        var note = From("2026-01-05T09:00", Repeat.Never);
        Assert.False(Reminders.IsDue(note, At("2026-01-05T08:59:59")));
        Assert.True(Reminders.IsDue(note, At("2026-01-05T09:00")));
        Assert.True(Reminders.IsDue(note, At("2026-03-01T00:00")));
        Assert.False(Reminders.IsDue(note with { DeletedAt = At("2026-01-01") }, At("2026-03-01")));
        Assert.False(Reminders.IsDue(Reminders.Done(note, At("2026-01-05T09:01")), At("2027-01-01")));
    }

    [Theory]
    [InlineData("2026-01-05T09:00", Repeat.Daily, "2026-01-05T09:01", "2026-01-06T09:00")]
    [InlineData("2026-01-05T09:00", Repeat.Daily, "2026-02-01T10:00", "2026-02-02T09:00")]     // missed ones are not repeated
    [InlineData("2026-01-09T09:00", Repeat.Weekdays, "2026-01-09T09:01", "2026-01-12T09:00")]
    [InlineData("2026-01-05T09:00", Repeat.Weekly, "2026-01-05T09:01", "2026-01-12T09:00")]
    [InlineData("2026-01-31T09:00", Repeat.Monthly, "2026-01-31T09:01", "2026-02-28T09:00")]
    [InlineData("2026-01-31T09:00", Repeat.Monthly, "2026-02-28T09:01", "2026-03-31T09:00")]   // back to the 31st
    [InlineData("2024-02-29T09:00", Repeat.Yearly, "2024-02-29T09:01", "2025-02-28T09:00")]
    [InlineData("2024-02-29T09:00", Repeat.Yearly, "2027-03-01T09:01", "2028-02-29T09:00")]
    public void Done_moves_to_the_next_time_after_now(string start, Repeat repeat, string now, string next)
    {
        var done = Reminders.Done(From(start, repeat), At(now));
        Assert.Equal(DateTime.Parse(next, CultureInfo.InvariantCulture), done.Due);
        Assert.False(done.IsDone);
        Assert.False(Reminders.IsDue(done, At(now)));
        Assert.True(Reminders.IsDue(done, At(next)));
    }

    [Fact]
    public void Snoozing_waits_and_then_returns()
    {
        var note = Reminders.Snooze(From("2026-01-05T09:00", Repeat.Daily), At("2026-01-05T09:10"));
        Assert.False(Reminders.IsDue(note, At("2026-01-05T09:09")));
        Assert.True(Reminders.IsDue(note, At("2026-01-05T09:10")));
        var done = Reminders.Done(note, At("2026-01-05T09:11"));
        Assert.Null(done.SnoozedUntil);
        Assert.Equal(new DateTime(2026, 1, 6, 9, 0, 0), done.Due);
    }

    [Fact]
    public void Setting_a_new_time_makes_a_finished_reminder_active()
    {
        var done = Reminders.Done(From("2026-01-05T09:00", Repeat.Never), At("2026-01-05T09:01"));
        Assert.True(done.IsDone);
        var again = Reminders.Set(done, new(2026, 2, 1, 9, 0, 0), Repeat.Never);
        Assert.True(Reminders.IsDue(again, At("2026-02-01T09:00")));
    }

    [Fact]
    public void Changing_only_the_time_keeps_the_day_of_the_month()
    {
        var note = Reminders.Done(From("2026-01-31T09:00", Repeat.Monthly), At("2026-01-31T09:01"));
        note = Reminders.SetTime(note, TimeSpan.FromHours(10));
        Assert.Equal(new DateTime(2026, 2, 28, 10, 0, 0), note.Due);
        Assert.Equal(new DateTime(2026, 3, 31, 10, 0, 0), Reminders.Done(note, At("2026-02-28T10:01")).Due);
    }

    [Fact]
    public void Monday_to_friday_never_starts_on_a_weekend() =>
        Assert.Equal(new DateTime(2026, 1, 12, 9, 0, 0), From("2026-01-10T09:00", Repeat.Weekdays).Due);

    [Fact]
    public void The_end_of_time_ends_a_repeat() =>
        Assert.True(Reminders.Done(From("9999-12-31T09:00", Repeat.Yearly), At("9999-12-31T09:01")).IsDone);
}

public class NoteLookTests
{
    private static readonly MonitorInfo Main = new("m", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1, true);
    private static readonly MonitorInfo Left = new("l", new(-1920, 0, 1920, 1080), new(-1920, 0, 1920, 1080), 1, false);

    [Fact]
    public void A_note_stays_put_while_its_bar_can_be_reached()
    {
        var note = new PixelRect(-1800, 900, 260, 260);
        Assert.Equal(note, NotePlacement.Fit(note, [Main, Left]));
        Assert.Equal(new PixelRect(1800, 0, 260, 260), NotePlacement.Fit(new(1800, 0, 260, 260), [Main]));
    }

    [Theory]
    [InlineData(-1800, 900)]
    [InlineData(1900, 100)]
    [InlineData(100, 1030)]
    [InlineData(100, -200)]
    [InlineData(99999, 99999)]
    public void A_note_out_of_reach_comes_back_onto_a_screen(int x, int y)
    {
        var moved = NotePlacement.Fit(new(x, y, 260, 260), [Main]);
        Assert.InRange(moved.X, 0, 1920 - 260);
        Assert.InRange(moved.Y, 0, 1040 - 260);
        Assert.Equal((260, 260), (moved.Width, moved.Height));
    }

    [Fact]
    public void A_note_larger_than_the_screen_is_made_to_fit() =>
        Assert.Equal(new PixelRect(0, 0, 1920, 1040), NotePlacement.Fit(new(5000, 5000, 4000, 4000), [Main]));

    [Fact]
    public void Text_is_readable_on_every_colour()
    {
        Assert.True(NoteColours.All.Count >= 6);
        foreach (var c in NoteColours.All)
        {
            foreach (var paper in new[] { c.Paper, c.Bar })
                Assert.True(Contrast(paper, NoteColours.Ink(false)) >= 7, c.Name);
            foreach (var paper in new[] { c.DarkPaper, c.DarkBar })
                Assert.True(Contrast(paper, NoteColours.Ink(true)) >= 7, c.Name);
        }

        Assert.Equal(NoteColours.All[0], NoteColours.Find("nope"));
    }

    private static double Contrast(Rgb x, Rgb y)
    {
        static double Light(Rgb c) => 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        static double Part(byte v) => v / 255.0 <= 0.03928 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        var (high, low) = (Math.Max(Light(x), Light(y)), Math.Min(Light(x), Light(y)));
        return (high + 0.05) / (low + 0.05);
    }
}

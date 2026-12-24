using Deck.Core.Storage;

namespace Deck.Core.Tests.Storage;

public sealed class SaveFolderSyncTests : IDisposable
{
    private const string File1 = "apps/clock/settings.json";
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly TempFolder temp = new();
    private readonly ManualClock clock = new();
    private readonly string shared;
    private readonly Pc a;
    private readonly Pc b;

    /// <summary>One PC with its own local copy, sharing the save folder with the other.</summary>
    private sealed class Pc(TempFolder temp, string name, ManualClock clock, string shared)
    {
        private readonly SaveFolderSync sync = new(temp[$"{name}/data"], temp[$"{name}/baseline.json"], clock);
        public string this[string file] => temp[$"{name}/data/{file}"];
        public void Write(string file, string json, int minute) => Put(this[file], json, minute);
        public string? Read(string file) => File.Exists(this[file]) ? File.ReadAllText(this[file]) : null;
        public Task<SyncReport> Sync(string? folder = null) => sync.SyncAsync(folder ?? shared, TestContext.Current.CancellationToken);
        public void Delete(string file) => sync.Delete(file);
        public void Forget(string file) => sync.Forget(file);
    }

    public SaveFolderSyncTests()
    {
        shared = temp["shared"];
        a = new(temp, "a", clock, shared);
        b = new(temp, "b", clock, shared);
    }

    public void Dispose() => temp.Dispose();

    private static void Put(string path, string json, int minute)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
        File.SetLastWriteTimeUtc(path, Base.AddMinutes(minute));
    }

    private string Shared(string file) => Path.Combine(shared, file);
    private string? ReadShared(string file) => File.Exists(Shared(file)) ? File.ReadAllText(Shared(file)) : null;
    private string[] Conflicts() => Directory.Exists(shared)
        ? Directory.GetFiles(shared, "*.conflict-*", SearchOption.AllDirectories) : [];

    private async Task BothHave(string json)
    {
        a.Write(File1, json, 0);
        await a.Sync();
        await b.Sync();
        Assert.Equal(json, b.Read(File1));
    }

    [Fact]
    public async Task Local_change_is_copied_to_the_save_folder()
    {
        a.Write(File1, "1", 0);
        Assert.Equal(SyncState.UpToDate, (await a.Sync()).State);
        Assert.Equal("1", ReadShared(File1));
        a.Write(File1, "2", 1);
        await a.Sync();
        Assert.Equal("2", ReadShared(File1));
    }

    [Fact]
    public async Task Damaged_local_file_is_set_aside_and_the_good_copy_restored()
    {
        await BothHave("1");
        a.Write(File1, "{ \"cut off", 1);
        var report = await a.Sync();
        Assert.Equal(("1", "1"), (ReadShared(File1), a.Read(File1)));
        var kept = Assert.Single(report.DamagedCopies!);
        Assert.Equal("{ \"cut off", File.ReadAllText(kept));
        Assert.Equal([File1], report.UpdatedLocally);
    }

    [Fact]
    public async Task Damaged_local_file_is_never_sent_to_an_empty_folder()
    {
        a.Write(File1, "", 1);
        Assert.Single((await a.Sync()).DamagedCopies!);
        Assert.Null(ReadShared(File1));
    }

    [Fact]
    public async Task Defaults_written_after_damage_do_not_replace_the_good_shared_copy()
    {
        await BothHave("1");
        a.Forget(File1);
        a.Write(File1, "2", 5);
        await a.Sync();
        Assert.Equal(("1", "1"), (ReadShared(File1), a.Read(File1)));
        Assert.Equal("2", File.ReadAllText(Assert.Single(Conflicts())));
    }

    [Fact]
    public async Task Save_folder_change_is_copied_locally_and_reported()
    {
        await BothHave("1");
        a.Write(File1, "2", 1);
        await a.Sync();
        var report = await b.Sync();
        Assert.Equal("2", b.Read(File1));
        Assert.Equal([File1], report.UpdatedLocally);
        Assert.Empty(report.ConflictCopies);
    }

    [Theory]
    [InlineData(5, 9)]
    [InlineData(9, 5)]
    public async Task Changed_on_both_keeps_newer_and_a_copy_of_the_other(int aMinute, int bMinute)
    {
        await BothHave("0");
        a.Write(File1, "11", aMinute);
        b.Write(File1, "22", bMinute);
        await a.Sync();
        var report = await b.Sync();

        var (newer, older) = aMinute > bMinute ? ("11", "22") : ("22", "11");
        Assert.Equal(newer, b.Read(File1));
        Assert.Equal(newer, ReadShared(File1));
        var copy = Assert.Single(Conflicts());
        Assert.Equal(older, File.ReadAllText(copy));
        Assert.EndsWith("settings.conflict-20260102-030405.json", copy);
        Assert.Single(report.ConflictCopies);
    }

    [Fact]
    public async Task Same_change_on_both_is_not_a_conflict()
    {
        await BothHave("0");
        a.Write(File1, "5", 1);
        b.Write(File1, "5", 2);
        await a.Sync();
        await b.Sync();
        Assert.Empty(Conflicts());
    }

    [Fact]
    public async Task New_pc_takes_existing_settings_over_defaults()
    {
        a.Write(File1, "\"mine\"", 0);
        await a.Sync();
        b.Write(File1, "\"fresh\"", 60);
        await b.Sync();
        Assert.Equal("\"mine\"", b.Read(File1));
        Assert.Equal("\"mine\"", ReadShared(File1));
        Assert.Equal("\"fresh\"", File.ReadAllText(Assert.Single(Conflicts())));
    }

    [Fact]
    public async Task Moving_to_another_folder_follows_the_new_pc_rule()
    {
        a.Write(File1, "\"old folder\"", 0);
        await a.Sync();
        Put(temp["other/" + File1], "\"new folder\"", 1);
        var report = await a.Sync(temp["other"]);
        Assert.Equal("\"new folder\"", a.Read(File1));
        Assert.Single(report.ConflictCopies);
        Assert.Equal("\"old folder\"", ReadShared(File1));
    }

    [Fact]
    public async Task Empty_save_folder_never_deletes_local_files()
    {
        await BothHave("1");
        Directory.Delete(shared, true);
        await b.Sync();
        Assert.Equal("1", b.Read(File1));
        Assert.Equal("1", ReadShared(File1));
    }

    [Fact]
    public async Task Missing_local_file_is_restored()
    {
        await BothHave("1");
        File.Delete(b[File1]);
        await b.Sync();
        Assert.Equal("1", b.Read(File1));
    }

    [Fact]
    public async Task Unavailable_folder_reports_and_keeps_local_changes()
    {
        await BothHave("1");
        a.Write(File1, "2", 1);
        var free = Enumerable.Range('D', 23).Select(c => $"{(char)c}:\\").First(d => !Directory.Exists(d));
        Assert.Equal(SyncState.FolderUnavailable, (await a.Sync(free + "Deck")).State);
        Assert.Equal("2", a.Read(File1));
        await a.Sync();
        Assert.Equal("2", ReadShared(File1));
        Assert.Empty(Conflicts());
    }

    [Fact]
    public async Task Deleted_file_does_not_return_from_another_pc()
    {
        await BothHave("1");
        clock.Now = Base.AddMinutes(10);
        a.Delete(File1);
        Assert.Null(a.Read(File1));
        await a.Sync();
        await b.Sync();
        await a.Sync();
        Assert.Null(a.Read(File1));
        Assert.Null(b.Read(File1));
        Assert.Null(ReadShared(File1));
    }

    [Fact]
    public async Task Edit_after_delete_is_kept()
    {
        await BothHave("1");
        clock.Now = Base.AddMinutes(10);
        a.Delete(File1);
        b.Write(File1, "2", 20);
        await a.Sync();
        await b.Sync();
        await a.Sync();
        Assert.Equal("2", a.Read(File1));
        Assert.Equal("2", b.Read(File1));
    }

    [Fact]
    public async Task File_can_be_created_again_after_deletion()
    {
        await BothHave("1");
        clock.Now = Base.AddMinutes(10);
        a.Delete(File1);
        await a.Sync();
        a.Write(File1, "3", 30);
        await a.Sync();
        await b.Sync();
        Assert.Equal("3", b.Read(File1));
    }

    [Fact]
    public async Task Locked_file_reports_Failed_and_other_files_still_sync()
    {
        a.Write(File1, "1", 0);
        a.Write("appearance.json", "2", 0);
        using (File.Open(a[File1], FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var report = await a.Sync();
            Assert.Equal(SyncState.Failed, report.State);
            Assert.Contains("settings.json", report.Error);
        }

        Assert.Equal("2", ReadShared("appearance.json"));
        Assert.Equal(SyncState.UpToDate, (await a.Sync()).State);
        Assert.Equal("1", ReadShared(File1));
    }

    [Fact]
    public async Task Half_written_file_in_the_save_folder_is_not_taken()
    {
        await BothHave("1");
        Put(Shared(File1), "{ \"half", 5);
        Assert.Equal(SyncState.Failed, (await b.Sync()).State);
        Assert.Equal("1", b.Read(File1));
    }

    [Fact]
    public async Task Conflict_and_damaged_copies_are_not_synced()
    {
        Put(Shared("apps/clock/settings.conflict-1.json"), "1", 0);
        a.Write("apps/clock/settings.damaged-1.json", "1", 0);
        a.Write("apps/clock/settings.json.tmp", "1", 0);
        await a.Sync();
        Assert.Null(a.Read("apps/clock/settings.conflict-1.json"));
        Assert.Null(ReadShared("apps/clock/settings.damaged-1.json"));
        Assert.Null(ReadShared("apps/clock/settings.json.tmp"));
    }

    [Fact]
    public async Task Other_files_in_the_save_folder_are_left_alone()
    {
        Put(Shared("budget.json"), "1", 0);
        Put(Shared("work/plan.json"), "1", 0);
        await a.Sync();
        Assert.Null(a.Read("budget.json"));
        Assert.Null(a.Read("work/plan.json"));
        Assert.Equal("1", ReadShared("budget.json"));
    }
}

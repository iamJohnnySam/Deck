using Deck.Core.Pins;
using Deck.Core.Settings;
using Deck.Core.Storage;

namespace Deck.Core.Tests.Storage;

public sealed class JsonFileStoreTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly JsonFileStore store;

    public JsonFileStoreTests() => store = new(folder.Path, new ManualClock());
    public void Dispose() => folder.Dispose();

    [Fact]
    public void Missing_file_gives_defaults_and_writes_nothing()
    {
        var result = store.Load<MachineSettings>("machine.json");
        Assert.Equal(400, result.Value.DwellMs);
        Assert.Null(result.DamagedCopyPath);
        Assert.Empty(Directory.GetFileSystemEntries(folder.Path));
    }

    [Fact]
    public void Save_then_load_round_trips()
    {
        string? saved = null;
        store.Saved += path => saved = path;
        store.Save("apps/a/machine.json", new MachineSettings
        {
            DwellMs = 300,
            Pins = [new("1", "Notepad", PinKind.Program, @"C:\Windows\notepad.exe")],
            Apps = { ["clock"] = new AppState { Hidden = true, Order = 2 } },
        });

        var value = store.Load<MachineSettings>("apps/a/machine.json").Value;
        Assert.Equal(300, value.DwellMs);
        Assert.Equal("Notepad", Assert.Single(value.Pins).Name);
        Assert.True(value.Apps["clock"].Hidden);
        Assert.Equal("apps/a/machine.json", saved);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    public void Damaged_file_gives_defaults_and_is_kept(string content)
    {
        folder.Write("machine.json", content);
        var result = store.Load<MachineSettings>("machine.json");
        Assert.Equal(400, result.Value.DwellMs);
        Assert.NotNull(result.DamagedCopyPath);
        Assert.Equal(content, File.ReadAllText(result.DamagedCopyPath));
    }

    [Fact]
    public void A_second_damaged_file_does_not_replace_the_first_copy()
    {
        folder.Write("machine.json", "first");
        var first = store.Load<MachineSettings>("machine.json").DamagedCopyPath!;
        folder.Write("machine.json", "second");
        var second = store.Load<MachineSettings>("machine.json").DamagedCopyPath!;
        Assert.Equal("first", File.ReadAllText(first));
        Assert.Equal("second", File.ReadAllText(second));
    }

    [Fact]
    public void Interrupted_save_leaves_the_old_file()
    {
        store.Save("machine.json", new MachineSettings { DwellMs = 300 });
        folder.Write("machine.json.tmp", "{ half");
        Assert.Equal(300, store.Load<MachineSettings>("machine.json").Value.DwellMs);
        store.Save("machine.json", new MachineSettings { DwellMs = 350 });
        Assert.Equal(350, store.Load<MachineSettings>("machine.json").Value.DwellMs);
    }

    [Fact]
    public void Unknown_fields_survive_load_and_save()
    {
        folder.Write("machine.json", """{ "dwellMs": 300, "fromTheFuture": { "x": 1 } }""");
        var value = store.Load<MachineSettings>("machine.json").Value;
        store.Save("machine.json", value with { DwellMs = 310 });
        Assert.Contains("fromTheFuture", folder.Read("machine.json"));
        Assert.Contains("310", folder.Read("machine.json"));
    }

    [Fact]
    public void Damaged_file_is_announced()
    {
        using var temp = new TempFolder();
        temp.Write("machine.json", "{ oops");
        var reader = new JsonFileStore(temp.Path, new ManualClock());
        List<string> announced = [];
        reader.Damaged += announced.Add;
        reader.Load<MachineSettings>("machine.json");
        Assert.Equal(["machine.json"], announced);
    }

    [Fact]
    public void File_held_by_another_program_for_a_moment_still_loads()
    {
        using var temp = new TempFolder();
        temp.Write("machine.json", "{ \"dwellMs\": 310 }");
        var holder = new FileStream(temp["machine.json"], FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Its own thread, because on a busy PC a shared one can come later than the store is willing to wait.
        var release = new Thread(() =>
        {
            Thread.Sleep(150);
            holder.Dispose();
        });
        release.Start();
        try
        {
            Assert.Equal(310, new JsonFileStore(temp.Path, new ManualClock()).Load<MachineSettings>("machine.json").Value.DwellMs);
        }
        finally
        {
            release.Join();
        }
    }

    [Fact]
    public void Two_writers_of_one_file_never_collide()
    {
        using var temp = new TempFolder();
        Parallel.For(0, 4, _ =>
        {
            for (var i = 0; i < 15; i++)
                AtomicFile.Write(temp["a.json"], "1"u8);
        });
        Assert.Equal(["a.json"], Directory.GetFiles(temp.Path).Select(Path.GetFileName));
    }
}

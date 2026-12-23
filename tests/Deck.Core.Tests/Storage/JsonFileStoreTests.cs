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
        Assert.Equal(250, result.Value.DwellMs);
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
        Assert.Equal(250, result.Value.DwellMs);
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
}

using Deck.App.Apps;
using Deck.App.Settings;
using Deck.Core.Apps;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class BundledModulesTests : IDisposable
{
    private const string Id = "auto-clicker";
    private static readonly string ModuleDll = Path.Combine(AppContext.BaseDirectory, "Deck.TestModule.dll");
    private readonly TempFolder folder = new();
    private readonly LiveSettings<MachineSettings> machine;
    private readonly AppCatalog catalog;
    private readonly AppManager manager;

    private sealed class Added(InstalledApp app) : IDeckApp
    {
        public AppDescriptor Descriptor { get; } = app.Manifest.Describe(app.Folder);
        public object CreatePanel(AppSettings settings) => new();
        public void Invoke(string actionId) { }
    }

    public BundledModulesTests()
    {
        var clock = new ManualClock();
        var paths = new DeckPaths(folder["deck"]);
        machine = new(new JsonFileStore(paths.Root, clock), "machine.json");
        catalog = new([], machine);
        manager = new(new AppLibrary(folder["deck/apps"]), catalog, new AppSettingsRegistry(new JsonFileStore(paths.Data, clock), new JsonFileStore(paths.AppsLocal, clock), new FakeSecrets()),
            new SaveFolderSync(paths.Data, paths.Baseline, clock), paths, app => new Added(app));
        Module("bundled", ModuleDll);
    }

    public void Dispose() => folder.Dispose();

    private string Installed => folder[$"deck/apps/{Id}/Deck.TestModule.dll"];

    private void Module(string where, string dll)
    {
        folder.Write($"{where}/{Id}/deck.json", $$"""{ "manifestVersion": 1, "id": "{{Id}}", "name": "Auto clicker", "version": "1", "type": "module", "entry": "Deck.TestModule.dll" }""");
        File.Copy(dll, folder[$"{where}/{Id}/Deck.TestModule.dll"], overwrite: true);
    }

    private IReadOnlyList<string> Add() => BundledModules.Add(folder["bundled"], manager, machine);

    [Fact]
    public void A_new_module_is_added_and_approved()
    {
        Assert.Empty(Add());
        Assert.True(File.Exists(Installed));
        Assert.Equal(["module"], catalog.StateOf(Id).Approved);
        Assert.Equal([Id], machine.Current.ModulesAdded);
        manager.LoadInstalled();
        Assert.True(catalog.IsOn(Id));
    }

    [Fact]
    public void Existing_toolbar_state_is_kept()
    {
        catalog.Update(Id, s => s with { Enabled = false, Hidden = true, Order = 3 });
        Add();
        manager.LoadInstalled();
        Assert.Equal((false, true, 3), (catalog.StateOf(Id).Enabled, catalog.StateOf(Id).Hidden, catalog.StateOf(Id).Order));
        Assert.False(catalog.NeedsApproval(Id));
        Assert.False(catalog.IsOn(Id));
        catalog.SetEnabled(Id, true);
        Assert.True(catalog.IsOn(Id));
    }

    [Fact]
    public void A_removed_module_stays_removed()
    {
        Add();
        manager.LoadInstalled();
        Assert.Null(manager.Remove(Id, deleteData: false));
        Assert.Empty(Add());
        Assert.False(File.Exists(Installed));
    }

    [Fact]
    public void A_module_built_for_another_Deck_is_updated()
    {
        // A library that names no Deck stands in for one built for another version.
        Module("deck/apps", Path.Combine(AppContext.BaseDirectory, "Deck.Core.dll"));
        machine.Update(m => m with { ModulesAdded = [Id] });
        catalog.Update(Id, s => s with { Enabled = false, Hidden = true, Order = 3, Approved = ["module"] });
        Assert.Empty(Add());
        Assert.Equal(File.ReadAllBytes(ModuleDll), File.ReadAllBytes(Installed));
        Assert.Equal((false, true, 3), (catalog.StateOf(Id).Enabled, catalog.StateOf(Id).Hidden, catalog.StateOf(Id).Order));
    }

    [Fact]
    public void A_module_rebuilt_for_the_same_Deck_is_updated()
    {
        Add();
        File.AppendAllText(folder[$"bundled/{Id}/deck.json"], " ");
        File.WriteAllBytes(Installed, [.. File.ReadAllBytes(ModuleDll), 0]);
        Add();
        Assert.Equal(File.ReadAllBytes(ModuleDll), File.ReadAllBytes(Installed));
    }

    [Fact]
    public void A_bundled_module_that_cannot_be_read_is_reported()
    {
        using var locked = File.Open(folder[$"bundled/{Id}/deck.json"], FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Single(Add());
        Assert.False(File.Exists(Installed));
    }

    [Fact]
    public void The_users_own_app_with_the_same_id_is_left_alone()
    {
        folder.Write($"deck/apps/{Id}/deck.json", $$"""{ "manifestVersion": 1, "id": "{{Id}}", "name": "Mine", "version": "1", "type": "panel", "entry": "index.html" }""");
        folder.Write($"deck/apps/{Id}/index.html", "mine");
        machine.Update(m => m with { ModulesAdded = [Id] });
        Assert.Empty(Add());
        Assert.Equal("mine", folder.Read($"deck/apps/{Id}/index.html"));
    }

    [Fact]
    public void A_module_built_for_this_Deck_is_left_alone()
    {
        Add();
        var at = File.GetLastWriteTimeUtc(Installed);
        File.SetLastWriteTimeUtc(Installed, at.AddDays(-1));
        Add();
        Assert.Equal(at.AddDays(-1), File.GetLastWriteTimeUtc(Installed));
    }
}

using Deck.App.Apps;
using Deck.App.Settings;
using Deck.Core.Apps;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class AppManagerTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly FakeSecrets secrets = new();
    private readonly AppCatalog catalog;
    private readonly AppSettingsRegistry registry;
    private readonly SaveFolderSync sync;
    private readonly AppManager manager;

    private sealed class Added(InstalledApp app) : IDeckApp
    {
        public AppDescriptor Descriptor { get; } = app.Manifest.Describe(app.Folder);
        public object CreatePanel(AppSettings settings) => new();
        public void Invoke(string actionId) { }
    }

    public AppManagerTests()
    {
        var clock = new ManualClock();
        var paths = new DeckPaths(folder["deck"]);
        var data = new JsonFileStore(paths.Data, clock);
        catalog = new([new FakeApp("clock")], new LiveSettings<MachineSettings>(new JsonFileStore(paths.Root, clock), "machine.json"));
        registry = new(data, new JsonFileStore(paths.AppsLocal, clock), secrets);
        sync = new(paths.Data, paths.Baseline, clock);
        manager = new(new AppLibrary(folder["deck/apps"]), catalog, registry, sync, paths, app => new Added(app));
    }

    public void Dispose() => folder.Dispose();

    private string Source(string version = "1.0.0", string permissions = "\"storage\"", string id = "timer", string type = "panel", string entry = "index.html")
    {
        var name = Guid.NewGuid().ToString("N");
        folder.Write($"{name}/deck.json", $$"""
            { "manifestVersion": 1, "id": "{{id}}", "name": "Timer", "version": "{{version}}", "author": "Example", "type": "{{type}}", "entry": "{{entry}}",
              "permissions": [{{permissions}}], "network": ["api.example.com"],
              "settings": [ { "key": "minutes", "label": "M", "type": "number", "default": 25 }, { "key": "token", "label": "T", "type": "secret" },
                            { "key": "place", "label": "P", "type": "folder", "local": true } ] }
            """);
        folder.Write($"{name}/{entry}", "x");
        return folder[name];
    }

    private async Task<AppReviewViewModel> Review(string path)
    {
        var review = AppReviewViewModel.ForAdding(manager, path);
        await review.Ready;
        return review;
    }

    private async Task Add(string path)
    {
        using var review = await Review(path);
        review.ConfirmCommand.Execute(null);
        Assert.Null(review.Error);
    }

    [Fact]
    public async Task Everything_is_shown_before_anything_is_installed()
    {
        using var review = await Review(Source());
        Assert.Equal(("Add Timer?", "Version 1.0.0 by Example", "Add and turn on"), (review.Title, review.About, review.ConfirmLabel));
        Assert.Equal(["Save data, kept in your save folder", "Use the internet, only at api.example.com"], review.Asks);
        Assert.Null(review.Warning);
        Assert.Single(catalog.All);
        Assert.False(folder.Has("deck/apps/timer/deck.json"));

        var done = 0;
        review.Done += () => done++;
        review.ConfirmCommand.Execute(null);
        Assert.Equal(1, done);
        Assert.True(catalog.IsOn("timer"));
        Assert.True(folder.Has("deck/apps/timer/deck.json"));
    }

    [Fact]
    public async Task Cancelling_leaves_nothing_behind()
    {
        var review = await Review(Source());
        review.CancelCommand.Execute(null);
        review.Dispose();
        Assert.Single(catalog.All);
        Assert.Empty(Directory.GetFileSystemEntries(folder["deck/incoming"]));
    }

    [Fact]
    public async Task Problems_are_listed_and_nothing_can_be_added()
    {
        folder.Write("bad/deck.json", """{ "manifestVersion": 1, "id": "BAD" }""");
        using var review = await Review(folder["bad"]);
        Assert.True(review.Problems.Count > 1);
        Assert.False(review.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task Program_comes_with_a_plain_warning()
    {
        using var review = await Review(Source(type: "window", entry: "run.cmd"));
        Assert.Contains("anything you can", review.Warning);
    }

    [Fact]
    public void A_module_that_cannot_load_leaves_the_others()
    {
        foreach (var id in new[] { "broken", "fine" })
            folder.Write($"deck/apps/{id}/deck.json", $$"""{ "manifestVersion": 1, "id": "{{id}}", "name": "{{id}}", "version": "1", "type": "panel", "entry": "index.html" }""");
        var loading = new AppManager(new AppLibrary(folder["deck/apps"]), catalog, registry, sync, new DeckPaths(folder["deck"]),
            app => app.Manifest.Id == "broken" ? throw new ModuleException("broken was made for Deck 0.1.0.") : new Added(app));
        loading.LoadInstalled();
        Assert.Contains(catalog.All, a => a.Descriptor.Id == "fine");
        Assert.IsType<NotLoadedApp>(Assert.Single(catalog.All, a => a.Descriptor.Id == "broken"));
        Assert.Equal(["broken was made for Deck 0.1.0."], loading.LoadProblems);
    }

    [Fact]
    public void A_module_that_cannot_load_can_still_be_removed()
    {
        folder.Write("deck/apps/broken/deck.json", """{ "manifestVersion": 1, "id": "broken", "name": "Broken", "version": "1", "type": "module", "entry": "a.dll" }""");
        var loading = new AppManager(new AppLibrary(folder["deck/apps"]), catalog, registry, sync, new DeckPaths(folder["deck"]),
            _ => throw new ModuleException("Broken was made for Deck 0.1.0."));
        loading.LoadInstalled();
        var stand_in = Assert.Single(catalog.All, a => a.Descriptor.Id == "broken");
        Assert.Equal(AppKind.Module, stand_in.Descriptor.Kind);
        Assert.Null(loading.Remove("broken", deleteData: false));
        Assert.False(Directory.Exists(folder["deck/apps/broken"]));
    }

    [Fact]
    public void A_module_for_another_Deck_is_refused_before_it_is_added()
    {
        var source = Source(type: "module", entry: "app.dll");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Deck.Core.dll"), Path.Combine(source, "app.dll"), overwrite: true);
        Assert.Null(manager.Open(source, out var problems));
        Assert.Equal(["Timer was not made for Deck."], problems);
    }

    [Fact]
    public async Task Module_comes_with_a_plain_warning()
    {
        var source = Source(type: "module", entry: "app.dll");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Deck.TestModule.dll"), Path.Combine(source, "app.dll"), overwrite: true);
        using var review = await Review(source);
        Assert.Contains("runs inside Deck", review.Warning);
    }

    [Fact]
    public async Task Update_shows_both_versions_and_marks_what_is_new()
    {
        await Add(Source());
        using var review = await Review(Source("2.0.0", "\"storage\", \"links\""));
        Assert.Equal(("Update Timer?", "Version 1.0.0 to 2.0.0, by Example", "Update"), (review.Title, review.About, review.ConfirmLabel));
        Assert.Contains("New: Open web links in your browser", review.Asks);
        Assert.Contains("Save data, kept in your save folder", review.Asks);
        review.ConfirmCommand.Execute(null);
        Assert.True(catalog.IsOn("timer"));
        Assert.Equal("Version 2.0.0 by Example", catalog.All.Single(a => a.Descriptor.Id == "timer").Descriptor.About);
    }

    [Fact]
    public async Task Id_of_a_built_in_tool_is_refused()
    {
        using var review = await Review(Source(id: "clock"));
        Assert.Contains("clock", Assert.Single(review.Problems));
        Assert.False(review.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task Update_of_an_app_in_use_is_explained_and_the_old_one_stays()
    {
        await Add(Source());
        using var review = await Review(Source("2.0.0"));
        using (new FileStream(folder["deck/apps/timer/index.html"], FileMode.Open, FileAccess.Read, FileShare.None))
            review.ConfirmCommand.Execute(null);
        Assert.Contains("Close Timer", review.Error);
        Assert.Equal("Version 1.0.0 by Example", catalog.All.Single(a => a.Descriptor.Id == "timer").Descriptor.About);
    }

    private AppSettings Fill()
    {
        var settings = registry.For(catalog.All.Single(a => a.Descriptor.Id == "timer").Descriptor);
        settings.TrySet("minutes", SettingDefinition.Json(5), out _);
        settings.TrySet("place", SettingDefinition.Json("C:/x"), out _);
        settings.TrySetSecret("token", "hush", out _);
        folder.Write("deck/data/apps/timer/data.json", """{ "a": 1 }""");
        folder.Write("deck/data/apps/other/data.json", """{ "b": 1 }""");
        folder.Write("deck/apps-live/timer.json", "{}");
        return settings;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Saved_data_is_deleted_everywhere_only_when_chosen(bool delete)
    {
        await Add(Source());
        Fill();
        await sync.SyncAsync(folder["cloud"]);
        Assert.True(folder.Has("cloud/apps/timer/data.json"));

        using var review = AppReviewViewModel.ForRemoval(manager, "timer");
        Assert.Equal(("Remove Timer?", "Remove", false), (review.Title, review.ConfirmLabel, review.OptionChosen));
        Assert.NotNull(review.Option);
        review.OptionChosen = delete;
        review.ConfirmCommand.Execute(null);
        Assert.Null(review.Error);
        await sync.SyncAsync(folder["cloud"]);

        Assert.Single(catalog.All);
        Assert.False(Directory.Exists(folder["deck/apps/timer"]));
        string[] files = ["deck/data/apps/timer/data.json", "deck/data/apps/timer/settings.json", "deck/apps-local/timer.json", "cloud/apps/timer/data.json", "cloud/apps/timer/settings.json"];
        Assert.All(files, f => Assert.Equal(!delete, folder.Has(f)));
        Assert.Equal(delete ? null : "hush", secrets.Get("timer", "token"));
        Assert.True(folder.Has("cloud/apps/other/data.json"));
    }

    [Fact]
    public async Task Deleting_data_works_when_the_app_saved_nothing_on_this_pc()
    {
        await Add(Source());
        folder.Write("deck/apps-live/timer.json", "{}");
        Assert.False(Directory.Exists(folder["deck/apps-local"]));
        Assert.Null(manager.Remove("timer", deleteData: true));
        Assert.False(folder.Has("deck/apps-live/timer.json"));
    }

    [Fact]
    public async Task Removal_says_what_happens_on_other_pcs_and_to_passwords()
    {
        await Add(Source());
        using var review = AppReviewViewModel.ForRemoval(manager, "timer");
        Assert.Contains("passwords", review.Text);
        Assert.Contains("other PCs", review.Option);
    }

    [Fact]
    public async Task Update_leaves_an_app_that_is_off_turned_off()
    {
        await Add(Source());
        catalog.SetEnabled("timer", false);
        await Add(Source("2.0.0"));
        Assert.False(catalog.IsOn("timer"));
        Assert.False(catalog.NeedsApproval("timer"));
    }

    [Fact]
    public async Task Approval_turns_a_waiting_app_on()
    {
        await Add(Source());
        catalog.Put(new Added(new(AppManifest.Parse(File.ReadAllText(Path.Combine(Source("1.1.0", "\"storage\", \"notifications\""), "deck.json")), out _)!, folder.Path)));
        Assert.False(catalog.IsOn("timer"));
        using var review = AppReviewViewModel.ForApproval(manager, "timer");
        Assert.Equal(("Turn on Timer?", "Turn on"), (review.Title, review.ConfirmLabel));
        Assert.Contains("New: Show notifications", review.Asks);
        review.ConfirmCommand.Execute(null);
        Assert.True(catalog.IsOn("timer"));
    }

    [Fact]
    public async Task Unreadable_app_is_named()
    {
        await Add(Source());
        Assert.Empty(manager.Unreadable);
        folder.Write("deck/apps/timer/deck.json", "{ broken");
        Assert.Equal(["timer"], manager.Unreadable);
    }
}

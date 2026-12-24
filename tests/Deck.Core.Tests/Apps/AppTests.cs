using System.Text.Json;
using Deck.Core.Apps;
using Deck.Core.Pins;
using Deck.Core.Settings;
using Deck.Core.Storage;

namespace Deck.Core.Tests.Apps;

public sealed class AppTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly JsonFileStore synced;
    private readonly JsonFileStore local;
    private readonly FakeSecrets secrets = new();

    public AppTests()
    {
        synced = new(folder["data"], new ManualClock());
        local = new(folder["apps-local"], new ManualClock());
    }

    public void Dispose() => folder.Dispose();

    private static JsonElement Json<T>(T value) => SettingDefinition.Json(value);

    private static AppDescriptor Describe(string id, AppKind kind = AppKind.BuiltIn) => new(id, id, kind, "icon",
        [new("start", "Start"), new("stop", "Stop")],
        [
            new("minutes", "Minutes", SettingType.Number, Json(25), Min: 1, Max: 60),
            new("mode", "Mode", SettingType.Choice, Json("calm"), Choices: ["calm", "loud"]),
            new("sound", "Sound", SettingType.Toggle, Json(true)),
            new("name", "Name", SettingType.Text, Json("Timer")),
            new("tint", "Tint", SettingType.Colour, Json("#112233")),
            new("keys", "Keys", SettingType.Shortcut, Json("")),
            new("path", "Path", SettingType.Folder, Json(""), Local: true),
            new("token", "Token", SettingType.Secret, Json(""), Local: true),
        ]);

    private AppSettings Settings(string id) => new(Describe(id), synced, local, secrets);

    private sealed class FakeApp(string id, AppKind kind = AppKind.BuiltIn, params string[] asks) : IDeckApp
    {
        public AppDescriptor Descriptor { get; } = Describe(id, kind) with { Asks = asks };
        public object CreatePanel(AppSettings settings) => new();
        public void Invoke(string actionId) { }
    }

    [Fact]
    public void App_menu_order()
    {
        var menu = AppMenu.For(Describe("a"));
        Assert.Equal(["Open", "Start", "Stop", "Settings...", "Hide from toolbar", "Turn off"], menu.Select(m => m.Label));
        Assert.Equal(["start", "stop"], menu.Where(m => m.Command == MenuCommand.Action).Select(m => m.ActionId));
        Assert.Equal(["Settings..."], menu.Where(m => m.SeparatorBefore).Select(m => m.Label));
    }

    [Theory]
    [InlineData(AppKind.Panel)]
    [InlineData(AppKind.Window)]
    public void Added_apps_can_be_removed(AppKind kind) =>
        Assert.Equal((MenuCommand.Remove, "Remove..."), AppMenu.For(Describe("a", kind)).Select(m => (m.Command, m.Label)).Last());

    [Theory]
    [InlineData(PinKind.Program, true)]
    [InlineData(PinKind.File, true)]
    [InlineData(PinKind.Folder, true)]
    [InlineData(PinKind.Link, false)]
    public void Pin_menu_order(PinKind kind, bool hasLocation)
    {
        string[] expected = hasLocation
            ? ["Open", "Open file location", "Settings...", "Unpin"]
            : ["Open", "Settings...", "Unpin"];
        Assert.Equal(expected, AppMenu.For(new PinnedItem("1", "x", kind, "t")).Select(m => m.Label));
    }

    [Fact]
    public void Defaults_apply_until_changed_and_changes_persist()
    {
        var settings = Settings("a");
        var changed = new List<string>();
        settings.Changed += changed.Add;
        Assert.Equal(25, settings.Get<int>("minutes"));
        Assert.True(settings.TrySet("minutes", Json(30), out _));
        Assert.Equal(30, Settings("a").Get<int>("minutes"));
        Assert.Equal(["minutes"], changed);
    }

    [Fact]
    public void Changing_one_app_leaves_another_untouched()
    {
        Settings("a").TrySet("minutes", Json(30), out _);
        Assert.Equal(25, Settings("b").Get<int>("minutes"));
    }

    [Fact]
    public void Damaged_settings_affect_only_that_app()
    {
        Settings("a").TrySet("minutes", Json(30), out _);
        Settings("b").TrySet("minutes", Json(40), out _);
        folder.Write("data/apps/a/settings.json", "{ oops");
        var a = Settings("a");
        Assert.Equal(25, a.Get<int>("minutes"));
        Assert.NotNull(a.DamagedCopyPath);
        Assert.Equal(40, Settings("b").Get<int>("minutes"));
    }

    [Fact]
    public void One_unusable_saved_value_falls_back_alone()
    {
        folder.Write("data/apps/a/settings.json", """{ "minutes": "lots", "mode": "loud" }""");
        Assert.Equal(25, Settings("a").Get<int>("minutes"));
        Assert.Equal("loud", Settings("a").Get<string>("mode"));
    }

    [Theory]
    [InlineData("minutes", "0", "Enter a number from 1 to 60.")]
    [InlineData("minutes", "61", "Enter a number from 1 to 60.")]
    [InlineData("minutes", "\"ten\"", "Enter a number from 1 to 60.")]
    [InlineData("mode", "\"silent\"", "Choose one of the listed options.")]
    [InlineData("sound", "1", "Choose on or off.")]
    [InlineData("name", "5", "Enter text.")]
    [InlineData("tint", "\"red\"", "Enter a colour such as #4F7CAC.")]
    [InlineData("keys", "\"D\"", "Use Ctrl, Alt or Win with another key.")]
    [InlineData("nope", "1", "This app has no such setting.")]
    public void Unusable_values_are_rejected_with_a_message(string key, string json, string message)
    {
        var settings = Settings("a");
        Assert.False(settings.TrySet(key, JsonDocument.Parse(json).RootElement, out var error));
        Assert.Equal(message, error);
        Assert.False(folder.Has("data/apps/a/settings.json"));
    }

    [Fact]
    public void Reset_restores_defaults()
    {
        var settings = Settings("a");
        settings.TrySet("minutes", Json(30), out _);
        settings.TrySet("path", Json("C:\\x"), out _);
        settings.Reset();
        Assert.Equal(25, settings.Get<int>("minutes"));
        Assert.Equal("", Settings("a").Get<string>("path"));
    }

    [Fact]
    public void Local_settings_are_not_in_the_synced_file()
    {
        var settings = Settings("a");
        settings.TrySet("minutes", Json(30), out _);
        settings.TrySet("path", Json("C:\\only-here"), out _);
        Assert.DoesNotContain("only-here", folder.Read("data/apps/a/settings.json"));
        Assert.Contains("only-here", folder.Read("apps-local/a.json"));
        Assert.Equal("C:\\only-here", Settings("a").Get<string>("path"));
    }

    [Theory]
    [InlineData("com.example.timer", true)]
    [InlineData("deck-notes", true)]
    [InlineData("..", false)]
    [InlineData("a/../b", false)]
    [InlineData("a\\b", false)]
    [InlineData("Upper", false)]
    [InlineData("con", false)]
    [InlineData("", false)]
    public void Ids_must_be_safe_folder_names(string id, bool valid) => Assert.Equal(valid, AppDescriptor.IsValidId(id));

    [Fact]
    public void Unsafe_id_cannot_reach_the_disk() => Assert.Throws<ArgumentException>(() => Settings("../x"));

    [Fact]
    public void Secrets_are_never_written_to_a_file()
    {
        var settings = Settings("a");
        List<string> changed = [];
        settings.Changed += changed.Add;
        Assert.True(settings.TrySetSecret("token", "hush-hush", out _));
        Assert.Equal("hush-hush", Settings("a").GetSecret("token"));
        Assert.Null(Settings("b").GetSecret("token"));
        Assert.Equal(["token"], changed);

        Assert.False(settings.TrySet("token", Json("hush-hush"), out var error));
        Assert.NotNull(error);
        Assert.Throws<ArgumentException>(() => settings.Get<string>("token"));
        Assert.Throws<ArgumentException>(() => settings.GetSecret("name"));
        settings.TrySet("name", Json("x"), out _);
        settings.TrySet("path", Json("y"), out _);
        Assert.DoesNotContain(Directory.GetFiles(folder.Path, "*", SearchOption.AllDirectories), f => File.ReadAllText(f).Contains("hush"));
    }

    [Fact]
    public void Reset_or_an_empty_value_deletes_a_secret()
    {
        var settings = Settings("a");
        settings.TrySetSecret("token", "one", out _);
        Assert.True(settings.TrySetSecret("token", "", out _));
        Assert.Null(settings.GetSecret("token"));
        settings.TrySetSecret("token", "two", out _);
        settings.Reset();
        Assert.Null(settings.GetSecret("token"));
    }

    [Fact]
    public void Secret_that_is_too_long_is_refused()
    {
        Assert.False(Settings("a").TrySetSecret("token", new string('é', 1300), out var error));
        Assert.Contains("too long", error);
    }

    [Fact]
    public void Updated_app_gets_settings_for_its_new_version()
    {
        var registry = new AppSettingsRegistry(synced, local);
        var first = Describe("a");
        Assert.Same(registry.For(first), registry.For(first));
        var second = first with { Settings = [new("fresh", "Fresh", SettingType.Text, Json("new"))] };
        Assert.Equal("new", registry.For(second).Get<string>("fresh"));
    }

    private AppCatalog Catalog(params IDeckApp[] apps) =>
        new(apps, new LiveSettings<MachineSettings>(new JsonFileStore(folder.Path, new ManualClock()), "machine.json"));

    [Fact]
    public void Added_app_stays_off_until_approved()
    {
        var catalog = Catalog(new FakeApp("own"));
        var changes = 0;
        catalog.Changed += () => changes++;
        catalog.Put(new FakeApp("a", AppKind.Panel));
        Assert.Equal(1, changes);
        Assert.Equal(["own", "a"], catalog.All.Select(x => x.Descriptor.Id));
        Assert.True(catalog.NeedsApproval("a"));
        Assert.False(catalog.NeedsApproval("own"));

        catalog.SetEnabled("a", true);
        Assert.False(catalog.IsOn("a"));
        Assert.Equal(["own"], catalog.Visible.Select(x => x.Descriptor.Id));

        catalog.Approve("a");
        Assert.True(catalog.IsOn("a"));
        Assert.Equal(["own", "a"], catalog.Visible.Select(x => x.Descriptor.Id));
        catalog.SetEnabled("a", false);
        Assert.False(catalog.IsOn("a"));
        Assert.False(catalog.NeedsApproval("a"));
    }

    [Theory]
    [InlineData(false, "storage")]
    [InlineData(false)]
    [InlineData(true, "storage", "links", "notifications")]
    [InlineData(true, "storage", "links", "host:example.com")]
    [InlineData(true, "storage", "links", "program")]
    public void Update_that_asks_for_more_must_be_approved_again(bool asksAgain, params string[] asks)
    {
        var catalog = Catalog();
        catalog.Put(new FakeApp("a", AppKind.Panel, "storage", "links"));
        catalog.Approve("a");
        catalog.Put(new FakeApp("a", AppKind.Panel, asks));
        Assert.Single(catalog.All);
        Assert.Equal((asksAgain, !asksAgain), (catalog.NeedsApproval("a"), catalog.IsOn("a")));
    }

    [Fact]
    public void Removed_app_must_be_approved_again_if_it_returns()
    {
        var catalog = Catalog();
        catalog.Put(new FakeApp("a", AppKind.Panel));
        catalog.Approve("a");
        catalog.Remove("a");
        Assert.Empty(catalog.All);
        catalog.Put(new FakeApp("a", AppKind.Panel));
        Assert.True(catalog.NeedsApproval("a"));
    }

    [Fact]
    public void Added_app_cannot_take_the_place_of_a_built_in_one()
    {
        var catalog = Catalog(new FakeApp("own"));
        Assert.Throws<InvalidOperationException>(() => catalog.Put(new FakeApp("own", AppKind.Panel)));
        Assert.Throws<InvalidOperationException>(() => catalog.Remove("own"));
        Assert.Equal(AppKind.BuiltIn, Assert.Single(catalog.All).Descriptor.Kind);
    }

    [Fact]
    public void Hidden_app_is_in_All_but_not_Visible()
    {
        var machineStore = new JsonFileStore(folder.Path, new ManualClock());
        var machine = new LiveSettings<MachineSettings>(machineStore, "machine.json");
        var catalog = new AppCatalog([new FakeApp("a"), new FakeApp("b"), new FakeApp("c")], machine);
        Assert.Equal(["a", "b", "c"], catalog.Visible.Select(x => x.Descriptor.Id));

        catalog.SetHidden("a", true);
        catalog.SetEnabled("b", false);
        Assert.Equal(["c"], catalog.Visible.Select(x => x.Descriptor.Id));
        Assert.Equal(3, catalog.All.Count);

        var reloaded = new LiveSettings<MachineSettings>(machineStore, "machine.json");
        Assert.True(reloaded.Current.Apps["a"].Hidden);
        catalog.SetHidden("a", false);
        Assert.Equal(["a", "c"], catalog.Visible.Select(x => x.Descriptor.Id));
    }
}

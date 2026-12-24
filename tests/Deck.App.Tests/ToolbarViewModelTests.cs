using Deck.App.Platform;
using Deck.App.Toolbar;
using Deck.Core.Apps;
using Deck.Core.Pins;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class FakeApp(string id, Func<object>? panel = null, AppKind kind = AppKind.BuiltIn, string? icon = null) : IDeckApp
{
    public List<string> Invoked { get; } = [];
    public AppDescriptor Descriptor { get; } = new(id, id.ToUpperInvariant(), kind, "\uE700", [new("go", "Go")],
        [new("size", "Size", SettingType.Number, SettingDefinition.Json(5), 1, 10), new("token", "Token", SettingType.Secret, SettingDefinition.Json(""), Local: true)]) { IconFile = icon };
    public object CreatePanel(AppSettings settings) => panel?.Invoke() ?? $"panel of {id}";
    public void Invoke(string actionId) => Invoked.Add(actionId);
}

public sealed class FakeWindows : IWindowService
{
    public List<string> Opened { get; } = [];
    public void OpenSettings() => Opened.Add("settings");
    public void OpenAppSettings(string appId) => Opened.Add($"app:{appId}");
    public void OpenPinSettings(string pinId) => Opened.Add($"pin:{pinId}");
    public void AddApp(string path) => Opened.Add($"add:{path}");
    public void ApproveApp(string appId) => Opened.Add($"approve:{appId}");
    public void RemoveApp(string appId) => Opened.Add($"remove:{appId}");
}

public sealed class ToolbarViewModelTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly LiveSettings<MachineSettings> machine;
    private readonly FakeLauncher launcher = new();
    private readonly FakeWindows windows = new();
    private readonly FakeApp clock = new("clock");
    private readonly AppCatalog catalog;
    private readonly ToolbarViewModel vm;
    private int closeRequests;

    public ToolbarViewModelTests()
    {
        var store = new JsonFileStore(folder.Path, new ManualClock());
        machine = new(store, "machine.json");
        folder.Write("tool.exe", "x");
        folder.Write("plan.txt", "x");
        machine.Update(m => m with { Pins = [Pin("p1", "tool.exe"), Pin("p2", "plan.txt")] });
        catalog = new([clock, new FakeApp("broken", () => throw new InvalidOperationException("no luck"))], machine);
        vm = new(catalog, new AppSettingsRegistry(store, store), machine, launcher, windows);
        vm.CloseRequested += () => closeRequests++;
    }

    public void Dispose() => folder.Dispose();

    private sealed class ClosablePanel : IDisposable
    {
        public bool Closed { get; private set; }
        public void Dispose() => Closed = true;
    }

    [Fact]
    public void Toolbar_follows_apps_as_they_are_added_updated_and_removed()
    {
        var (first, second) = (new ClosablePanel(), new ClosablePanel());
        catalog.Put(new FakeApp("extra", () => first, AppKind.Panel));
        Assert.DoesNotContain(vm.Apps, a => a.Id == "extra");
        catalog.Approve("extra");
        Assert.Contains(vm.Apps, a => a.Id == "extra");

        vm.ActivateApp("extra");
        catalog.Put(new FakeApp("extra", () => second, AppKind.Panel));
        Assert.True(first.Closed);
        Assert.Null(vm.Panel);
        vm.ActivateApp("extra");
        Assert.Same(second, vm.Panel);

        catalog.Remove("extra");
        Assert.True(second.Closed);
        Assert.Null(vm.Panel);
        Assert.DoesNotContain(vm.Apps, a => a.Id == "extra");
    }

    [Fact]
    public void Panel_app_opens_before_it_gets_an_action()
    {
        var app = new FakeApp("extra", kind: AppKind.Panel);
        catalog.Put(app);
        catalog.Approve("extra");
        var item = vm.Apps.Single(a => a.Id == "extra");
        vm.RunMenu(item, item.Menu.Single(m => m.Command == MenuCommand.Action));
        Assert.Equal("panel of extra", vm.Panel);
        Assert.Equal(["go"], app.Invoked);
    }

    [Fact]
    public void Own_picture_shows_until_another_icon_is_chosen()
    {
        catalog.Put(new FakeApp("extra", kind: AppKind.Panel, icon: "C:/x/icon.png"));
        catalog.Approve("extra");
        StripItem Item() => vm.Apps.Single(a => a.Id == "extra");
        Assert.Equal(("C:/x/icon.png", null), (Item().Picture, Item().Glyph));
        catalog.Update("extra", s => s with { Icon = "\uE8A5" });
        Assert.Equal((null, "\uE8A5"), (Item().Picture, Item().Glyph));
    }

    private sealed class FakeWindowApp(string? problem) : IDeckApp, ILaunchedApp
    {
        public List<string?> Launches { get; } = [];
        public AppDescriptor Descriptor { get; } = new("win", "Win", AppKind.Window, "", [new("go", "Go")], []);
        public object CreatePanel(AppSettings settings) => throw new NotSupportedException();
        public void Invoke(string actionId) => throw new NotSupportedException();

        public string? Launch(AppSettings settings, string? actionId)
        {
            Launches.Add(actionId);
            return problem;
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("It would not start.")]
    public void Window_app_is_started_without_a_panel(string? problem)
    {
        var app = new FakeWindowApp(problem);
        catalog.Put(app);
        catalog.Approve("win");
        vm.ActivateApp("win");
        var item = vm.Apps.Single(a => a.Id == "win");
        vm.RunMenu(item, item.Menu.Single(m => m.Command == MenuCommand.Action));
        Assert.Equal([null, "go"], app.Launches);
        Assert.Null(vm.Panel);
        Assert.Equal(problem, vm.Message);
        Assert.Equal(problem is null ? 2 : 0, closeRequests);
    }

    [Fact]
    public void Removing_from_the_menu_asks_first()
    {
        catalog.Put(new FakeApp("extra", kind: AppKind.Panel));
        catalog.Approve("extra");
        var item = vm.Apps.Single(a => a.Id == "extra");
        vm.RunMenu(item, item.Menu.Single(m => m.Command == MenuCommand.Remove));
        Assert.Equal(["remove:extra"], windows.Opened);
        Assert.Contains(vm.Apps, a => a.Id == "extra");
    }

    [Fact]
    public void Item_picked_in_a_file_window_is_pinned_at_once()
    {
        folder.Write("new.txt", "x");
        vm.ShowAddPinCommand.Execute(null);
        Assert.True(vm.PinChosen(folder["new.txt"]));
        Assert.Contains(machine.Current.Pins, p => p.Target == folder["new.txt"]);
        Assert.False(vm.IsAddingPin);
    }

    [Fact]
    public void Choosing_to_pin_again_keeps_the_page_open_and_what_was_typed()
    {
        vm.ShowAddPinCommand.Execute(null);
        vm.NewPin = "https://exam";
        vm.ShowAddPinCommand.Execute(null);
        Assert.True(vm.IsAddingPin);
        Assert.Equal("https://exam", vm.NewPin);
    }

    [Fact]
    public void Picked_item_that_cannot_be_pinned_is_explained()
    {
        vm.ShowAddPinCommand.Execute(null);
        Assert.False(vm.PinChosen(folder["missing.txt"]));
        Assert.NotNull(vm.Message);
        Assert.True(vm.IsAddingPin);
    }

    private PinnedItem Pin(string id, string file) => new(id, file, PinKind.File, folder[file]);

    private void Choose(StripItem item, MenuCommand command) => vm.RunMenu(item, item.Menu.First(m => m.Command == command));

    private sealed class FakeLauncher : IItemLauncher
    {
        public string? Error { get; set; }
        public List<string> Opened { get; } = [];
        public string? Open(PinnedItem pin) { Opened.Add(pin.Id); return Error; }
        public string? OpenLocation(PinnedItem pin) { Opened.Add($"location:{pin.Id}"); return Error; }
    }

    [Fact]
    public void Shows_visible_apps_and_pins()
    {
        Assert.Equal(["CLOCK", "BROKEN"], vm.Apps.Select(a => a.Name));
        Assert.Equal(["p1", "p2"], vm.Pins.Select(p => p.Id));
    }

    [Fact]
    public void Opening_an_app_shows_its_panel_and_opening_it_again_closes_it()
    {
        vm.ActivateApp("clock");
        Assert.Equal(("panel of clock", "CLOCK"), (vm.Panel, vm.PanelTitle));
        vm.ActivateApp("clock");
        Assert.Null(vm.Panel);
    }

    [Fact]
    public void An_app_that_fails_shows_a_message_instead_of_crashing()
    {
        vm.ActivateApp("broken");
        Assert.Null(vm.Panel);
        Assert.Equal("BROKEN could not open: no luck", vm.Message);
    }

    [Fact]
    public void Opening_a_pin_asks_the_toolbar_to_close_unless_it_failed()
    {
        vm.ActivatePin("p1");
        Assert.Equal(["p1"], launcher.Opened);
        Assert.Equal(1, closeRequests);

        launcher.Error = "Not allowed.";
        vm.ActivatePin("p2");
        Assert.Equal("Not allowed.", vm.Message);
        Assert.Equal(1, closeRequests);
    }

    [Fact]
    public void App_menu_commands_work()
    {
        var item = vm.Apps[0];
        Choose(item, MenuCommand.Action);
        Assert.Equal(["go"], clock.Invoked);
        Choose(item, MenuCommand.Settings);
        Assert.Equal(["app:clock"], windows.Opened);
        Choose(item, MenuCommand.Open);
        Assert.NotNull(vm.Panel);
        Choose(item, MenuCommand.Hide);
        Assert.Equal(["broken"], vm.Apps.Select(a => a.Id));
        Assert.Null(vm.Panel);
        Choose(vm.Apps[0], MenuCommand.TurnOff);
        Assert.Empty(vm.Apps);
        Assert.False(catalog.StateOf("broken").Enabled);
    }

    [Fact]
    public void Pin_menu_commands_work()
    {
        var item = vm.Pins[0];
        Choose(item, MenuCommand.OpenLocation);
        Assert.Equal(["location:p1"], launcher.Opened);
        Choose(item, MenuCommand.Settings);
        Assert.Equal(["pin:p1"], windows.Opened);
        Choose(item, MenuCommand.Unpin);
        Assert.Equal(["p2"], vm.Pins.Select(p => p.Id));
        Assert.Equal("p2", Assert.Single(machine.Current.Pins).Id);
    }

    [Fact]
    public void Adding_and_moving_pins_is_saved()
    {
        Assert.True(vm.AddPin("https://example.com"));
        Assert.Equal(3, machine.Current.Pins.Count);
        Assert.False(vm.AddPin("https://example.com"));
        Assert.Equal("example.com is already pinned.", vm.Message);
        vm.MovePin("p1", 2);
        Assert.Equal(["p2", "example.com", "tool.exe"], machine.Current.Pins.Select(p => p.Id.StartsWith('p') && p.Id != "p1" ? p.Id : p.Name));
        Assert.Equal("p1", vm.Pins[2].Id);
    }

    [Fact]
    public async Task Missing_pins_are_marked_and_kept()
    {
        File.Delete(folder["tool.exe"]);
        await vm.CheckPinsAsync();
        Assert.Equal([true, false], vm.Pins.Select(p => p.IsMissing));
        vm.ActivatePin("p1");
        Assert.Empty(launcher.Opened);
        Assert.Equal("tool.exe was not found. It may have been moved or deleted.", vm.Message);
        Assert.Equal(2, vm.Pins.Count);
    }
}

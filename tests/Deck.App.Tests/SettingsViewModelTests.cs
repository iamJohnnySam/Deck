using System.Windows.Controls;
using System.Windows.Input;
using Deck.App.Apps;
using Deck.App.Platform;
using Deck.App.Settings;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Pins;
using Deck.Core.Motion;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

[Collection(TestApplication.Collection)]
public sealed class SettingsViewModelTests : IDisposable
{
    private static readonly MonitorInfo Main = new("one", new(0, 0, 1920, 1080), new(0, 0, 1920, 1032), 1, true);
    private readonly TempFolder folder = new();
    private readonly LiveSettings<MachineSettings> machine;
    private readonly LiveSettings<AppearanceSettings> appearance;
    private readonly AppSettingsRegistry registry;
    private readonly FakeHotkeys hotkeys = new();
    private readonly FakeWindows windows = new();
    private readonly AppCatalog catalog;
    private readonly ShortcutManager shortcuts;
    private readonly List<string> openedByShortcut = [];
    private readonly FakeApp clock = new("clock");

    public SettingsViewModelTests()
    {
        var store = new JsonFileStore(folder["root"], new ManualClock());
        var data = new JsonFileStore(folder["root/data"], new ManualClock());
        machine = new(store, "machine.json");
        machine.Update(m => m with { SaveFolder = folder["old"], Pins = [new("p", "Plan", PinKind.File, @"C:\plan.txt")] });
        appearance = new(data, "appearance.json");
        registry = new(data, store, new FakeSecrets());
        catalog = new([clock, new FakeApp("timer")], machine);
        shortcuts = new(hotkeys, machine, catalog, () => openedByShortcut.Add("toolbar"), openedByShortcut.Add);
        shortcuts.RegisterAll();
    }

    public void Dispose() => folder.Dispose();

    private SettingsViewModel Main_() => new(machine, appearance, catalog, shortcuts, windows, [Main]);
    private AppSettingsViewModel ForApp() => new(clock.Descriptor, registry.For(clock.Descriptor), catalog, shortcuts);

    [Fact]
    public void Animations_can_be_turned_off()
    {
        var vm = Main_();
        Assert.True(vm.Animate);
        vm.Animate = false;
        Assert.False(appearance.Current.Animate);
    }

    [Fact]
    public void Saved_secret_is_never_shown()
    {
        var editor = ForApp().Editors.Single(e => e.Type == SettingType.Secret);
        Assert.False(editor.IsSaved);
        editor.Text = "hush";
        Assert.True(editor.IsSaved);
        Assert.Equal("", editor.Text);
        Assert.Equal("hush", registry.For(clock.Descriptor).GetSecret("token"));

        editor.Text = new string('x', 5000);
        Assert.NotNull(editor.Error);
        Assert.Equal("", editor.Text);
        Assert.True(editor.IsSaved);

        editor.ForgetSecretCommand.Execute(null);
        Assert.False(editor.IsSaved);
        Assert.Null(editor.Error);
    }

    [Fact]
    public void Leaving_the_secret_box_saves_and_empties_it()
    {
        var editor = ForApp().Editors.Single(e => e.Type == SettingType.Secret);
        string? left = null;
        TestApplication.Run(_ =>
        {
            var box = new PasswordBox { DataContext = editor };
            SecretEntry.SetIsEnabled(box, true);
            box.Password = "hush";
            box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, box, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            left = box.Password;
        });
        Assert.Equal("", left);
        Assert.Equal("hush", registry.For(clock.Descriptor).GetSecret("token"));
    }

    [Fact]
    public void App_that_needs_approval_is_reviewed_before_it_turns_on()
    {
        using var vm = Main_();
        catalog.Put(new FakeApp("extra", kind: AppKind.Panel));
        var row = vm.Apps.Single(a => a.Id == "extra");
        Assert.True(row.NeedsApproval);
        Assert.True(row.IsAdded);
        row.IsOn = true;
        Assert.False(row.IsOn);
        Assert.Equal(["approve:extra"], windows.Opened);

        List<string?> changed = [];
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        catalog.Approve("extra");
        Assert.Same(row, vm.Apps.Single(a => a.Id == "extra"));
        Assert.NotEmpty(changed);
        Assert.Equal((true, false), (row.IsOn, row.NeedsApproval));
        row.IsOn = false;
        Assert.False(catalog.IsOn("extra"));
        row.RemoveCommand.Execute(null);
        Assert.Equal("remove:extra", windows.Opened[^1]);
        Assert.False(vm.Apps.Single(a => a.Id == "clock").IsAdded);
    }

    [Fact]
    public void Shortcut_of_a_removed_app_is_free_again()
    {
        catalog.Put(new FakeApp("extra", kind: AppKind.Panel));
        catalog.Approve("extra");
        Assert.Null(shortcuts.SetApp("extra", "Ctrl+Alt+E"));
        catalog.Remove("extra");
        Assert.Null(shortcuts.SetApp("clock", "Ctrl+Alt+E"));
    }

    [Fact]
    public void Windows_of_a_removed_app_are_closed()
    {
        var made = new List<FakeWindow>();
        var service = new WindowService(key => { made.Add(new(key)); return made[^1]; });
        service.OpenAppSettings("clock");
        service.ApproveApp("clock");
        service.OpenAppSettings("timer");
        service.AddApp(@"C:\apps\x.zip");
        service.RemoveApp("clock");
        Assert.Equal(["app:clock", "approve:clock", "app:timer", @"add:C:\apps\x.zip", "remove:clock"], made.Select(w => w.Key));
        service.CloseFor("clock");
        Assert.Equal(["app:clock", "approve:clock"], made.Where(w => w.IsClosed).Select(w => w.Key));
    }

    [Fact]
    public void App_list_follows_added_and_removed_apps()
    {
        using var vm = Main_();
        var before = vm.Apps;
        catalog.SetHidden("clock", true);
        Assert.Same(before, vm.Apps);
        catalog.Put(new FakeApp("extra", kind: AppKind.Panel));
        Assert.False(Assert.Single(vm.Apps, a => a.Id == "extra").IsOn);
        catalog.Remove("extra");
        Assert.DoesNotContain(vm.Apps, a => a.Id == "extra");
    }

    [Fact]
    public void Shortcut_in_use_shows_error_and_keeps_the_old_one()
    {
        hotkeys.TakenByOthers.Add("Ctrl+Alt+K");
        var vm = Main_();
        vm.ToggleShortcut = "Ctrl+Alt+K";
        Assert.Equal("Ctrl+Alt+K is already in use. Choose another.", vm.ShortcutError);
        Assert.Equal("Ctrl+Alt+D", vm.ToggleShortcut);
        Assert.Equal("Ctrl+Alt+D", hotkeys.Registered["toolbar"].Keys);
        Assert.Equal("Ctrl+Alt+D", machine.Current.ToggleShortcut);

        vm.ToggleShortcut = "Win+Shift+K";
        Assert.Null(vm.ShortcutError);
        Assert.Equal("Win+Shift+K", machine.Current.ToggleShortcut);
        hotkeys.Registered["toolbar"].Action();
        Assert.Equal(["toolbar"], openedByShortcut);
    }

    [Fact]
    public void The_stop_shortcut_is_set_here_and_kept_free_of_other_uses()
    {
        hotkeys.TakenByOthers.Add("Ctrl+Alt+K");
        var vm = new SettingsViewModel(machine, appearance, catalog, shortcuts, windows, [Main], stop: new(hotkeys, machine));
        Assert.Equal("Ctrl+Alt+S", vm.StopShortcut);
        vm.StopShortcut = "Ctrl+Alt+K";
        Assert.NotNull(vm.StopShortcutError);
        Assert.Equal("Ctrl+Alt+S", vm.StopShortcut);
        vm.StopShortcut = "Ctrl+Alt+D";
        Assert.NotNull(vm.StopShortcutError);
        vm.ToggleShortcut = "Ctrl+Alt+S";
        Assert.Contains("stops", vm.ShortcutError);
        Assert.Equal("Ctrl+Alt+D", vm.ToggleShortcut);
        vm.StopShortcut = "Ctrl+Alt+Q";
        Assert.Null(vm.StopShortcutError);
        vm.ToggleShortcut = "Ctrl+Alt+S";
        Assert.Null(vm.ShortcutError);
    }

    [Fact]
    public async Task Changing_save_folder_copies_data_and_never_deletes_the_old_folder()
    {
        var sync = new SaveFolderSync(folder["root/data"], folder["root/baseline.json"], new ManualClock());
        appearance.Update(a => a with { IconSize = 30 });
        await sync.SyncAsync(machine.Current.SaveFolder);

        var vm = Main_();
        vm.SaveFolder = folder["new"];
        await sync.SyncAsync(machine.Current.SaveFolder);
        Assert.True(folder.Has("old/appearance.json"));
        Assert.Equal(folder.Read("old/appearance.json"), folder.Read("new/appearance.json"));
        Assert.Equal("Your data is being copied here. The old folder is left as it is.", vm.SaveFolderNote);
    }

    [Theory]
    [InlineData("Deck")]
    [InlineData("")]
    public void Unusable_save_folder_is_refused(string value)
    {
        var vm = Main_();
        vm.SaveFolder = value;
        Assert.Equal(folder["old"], machine.Current.SaveFolder);
        Assert.Equal("Choose a full folder path.", vm.SaveFolderNote);
    }

    [Fact]
    public void Save_folder_cannot_be_inside_the_working_copy()
    {
        var vm = new SettingsViewModel(machine, appearance, catalog, shortcuts, windows, [Main], folder["root"]);
        vm.SaveFolder = folder["root/data"];
        Assert.Equal(folder["old"], machine.Current.SaveFolder);
        Assert.Equal("Deck keeps its working copy there. Choose another folder.", vm.SaveFolderNote);
    }

    [Theory]
    [InlineData(SyncState.UpToDate, "Everything is saved to this folder.")]
    [InlineData(SyncState.FolderUnavailable, "This folder is not available right now. Changes are kept on this PC and sent when it returns.")]
    [InlineData(SyncState.Failed, "Some files could not be saved: disk full")]
    public void Sync_state_is_explained(SyncState state, string text)
    {
        var vm = Main_();
        vm.ShowSync(new(state, [], [], state == SyncState.Failed ? "disk full" : null));
        Assert.Equal(text, vm.SyncText);
    }

    [Fact]
    public void Conflicts_are_reported()
    {
        var vm = Main_();
        vm.ShowSync(new(SyncState.UpToDate, [], [@"X:\a.conflict-1.json"], null));
        Assert.Equal("Everything is saved to this folder. Two PCs changed the same file, so the other version was kept as a.conflict-1.json.", vm.SyncText);
    }

    [Fact]
    public void Changes_apply_immediately()
    {
        var vm = Main_();
        vm.Side = Side.Left;
        vm.DwellMs = 300;
        vm.ZoneStartPercent = 25;
        vm.Theme = ThemeChoice.Dark;
        vm.Accent = "#0F8A7E";
        vm.Monitors[0].IsEnabled = false;
        Assert.Equal((Side.Left, 300, 0.25), (machine.Current.Side, machine.Current.DwellMs, machine.Current.ZoneStart));
        Assert.Equal((ThemeChoice.Dark, "#0F8A7E"), (appearance.Current.Theme, appearance.Current.Accent));
        Assert.Equal(["one"], machine.Current.DisabledMonitors);
    }

    [Fact]
    public void Choosing_a_colour_theme_brings_its_accent_which_can_still_be_changed()
    {
        var vm = Main_();
        vm.ColourTheme = ColourTheme.Find("web");
        Assert.Equal(("web", vm.ColourTheme.Accent), (appearance.Current.ColourTheme, appearance.Current.Accent));

        vm.Accent = "#0F8A7E";
        Assert.Equal(("web", "#0F8A7E"), (appearance.Current.ColourTheme, appearance.Current.Accent));
    }

    [Fact]
    public void Glass_and_movement_are_saved()
    {
        var vm = Main_();
        Assert.True(vm.Glass);
        (vm.Glass, vm.Feel, vm.Speed) = (false, MotionFeel.Calm, MotionSpeed.Snappy);
        Assert.Equal((false, MotionFeel.Calm, MotionSpeed.Snappy), (appearance.Current.Glass, appearance.Current.Feel, appearance.Current.Speed));
    }

    [Fact]
    public void Drawing_the_theme_list_again_does_not_undo_an_own_accent()
    {
        var vm = Main_();
        vm.Accent = "#0F8A7E";
        vm.ColourTheme = vm.ColourTheme;
        vm.ColourTheme = null!;
        Assert.Equal((ColourTheme.DefaultId, "#0F8A7E"), (appearance.Current.ColourTheme, appearance.Current.Accent));
    }

    [Fact]
    public void Unusable_accent_is_explained_and_not_saved()
    {
        var vm = Main_();
        vm.Accent = "blue";
        Assert.Equal("Enter a colour such as #4F7CAC.", vm.AccentError);
        Assert.Equal(AppearanceSettings.DefaultAccent, appearance.Current.Accent);
    }

    [Fact]
    public void Unfinished_accent_stays_in_the_box_until_it_is_replaced()
    {
        var vm = Main_();
        vm.Accent = "#1";
        Assert.Equal("#1", vm.Accent);
        vm.ChooseAccentCommand.Execute("#0F8A7E");
        Assert.Equal(("#0F8A7E", null), (vm.Accent, vm.AccentError));

        vm.Accent = "#1";
        vm.ColourTheme = ColourTheme.Find("moss");
        Assert.Equal((ColourTheme.Find("moss").Accent, null), (vm.Accent, vm.AccentError));
    }

    [Fact]
    public void Hidden_app_can_be_restored_from_the_Apps_page()
    {
        catalog.SetHidden("clock", true);
        var row = Main_().Apps.First(a => a.Id == "clock");
        Assert.False(row.IsShown);
        row.IsShown = true;
        Assert.Contains(catalog.Visible, a => a.Descriptor.Id == "clock");
        row.OpenSettingsCommand.Execute(null);
        Assert.Equal(["app:clock"], windows.Opened);
    }

    [Fact]
    public void Show_on_toolbar_cannot_be_changed_while_the_app_is_off_and_keeps_its_choice() => TestApplication.Run(application =>
    {
        using var theme = new Deck.App.Themes.ThemeService(application, appearance);
        var model = Main_();
        var window = new SettingsWindow(model) { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -9000, Top = -9000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        var pages = (System.Windows.Controls.ListBox)window.FindName("Navigation");
        pages.SelectedItem = pages.Items.Cast<System.Windows.Controls.ListBoxItem>().Single(i => Equals(i.Content, "Apps"));
        window.UpdateLayout();
        var row = model.Apps.First(a => a.Id == "clock");
        var show = Boxes(window).First(b => Equals(b.Content, "Show on toolbar") && b.DataContext == row);
        Assert.True(show.IsEnabled);
        row.IsOn = false;
        Assert.Equal((false, true), (show.IsEnabled, show.IsChecked));
        row.IsOn = true;
        Assert.Equal((true, true), (show.IsEnabled, show.IsChecked));
        window.Close();

        static IEnumerable<System.Windows.Controls.CheckBox> Boxes(System.Windows.DependencyObject from) =>
            Enumerable.Range(0, System.Windows.Media.VisualTreeHelper.GetChildrenCount(from)).Select(i => System.Windows.Media.VisualTreeHelper.GetChild(from, i))
                .SelectMany(c => c is System.Windows.Controls.CheckBox box ? [box] : Boxes(c));
    });

    [Fact]
    public void Each_setting_type_gets_its_editor_and_starts_with_its_value()
    {
        Assert.Equal([(SettingType.Number, "Size", "5"), (SettingType.Secret, "Token", "")],
            ForApp().Editors.Select(e => (e.Type, e.Label, e.Text)));
    }

    [Fact]
    public void Invalid_value_shows_its_message_and_is_not_saved()
    {
        var editor = ForApp().Editors[0];
        editor.Text = "50";
        Assert.Equal("Enter a number from 1 to 10.", editor.Error);
        Assert.Equal(5, registry.For(clock.Descriptor).Get<int>("size"));
        editor.Text = "7";
        Assert.Null(editor.Error);
        Assert.Equal(7, registry.For(clock.Descriptor).Get<int>("size"));
    }

    [Fact]
    public void Reset_restores_values_icon_and_shortcut()
    {
        var vm = ForApp();
        vm.Editors[0].Text = "7";
        vm.Icon = "\uE8A5";
        vm.Shortcut = "Ctrl+Alt+J";
        Assert.Equal("\uE8A5", catalog.StateOf("clock").Icon);
        vm.ResetCommand.Execute(null);
        Assert.Equal(("5", null, ""), (vm.Editors[0].Text, vm.Icon, vm.Shortcut));
        Assert.Null(catalog.StateOf("clock").Shortcut);
        Assert.DoesNotContain("app:clock", hotkeys.Registered.Keys);
    }

    [Fact]
    public void App_shortcut_opens_that_app_only_while_it_is_on()
    {
        var vm = ForApp();
        vm.Shortcut = "Ctrl+Alt+J";
        hotkeys.Registered["app:clock"].Action();
        Assert.Equal(["clock"], openedByShortcut);
        catalog.SetEnabled("clock", false);
        Assert.DoesNotContain("app:clock", hotkeys.Registered.Keys);
        catalog.SetEnabled("clock", true);
        Assert.Contains("app:clock", hotkeys.Registered.Keys);
    }

    [Fact]
    public void App_shortcut_cannot_repeat_the_toolbar_shortcut()
    {
        var vm = ForApp();
        vm.Shortcut = "Ctrl+Alt+D";
        Assert.Equal("Ctrl+Alt+D is already in use. Choose another.", vm.ShortcutError);
        Assert.Equal("", vm.Shortcut);
    }

    [Fact]
    public void Pin_settings_are_saved_and_checked()
    {
        var vm = new PinSettingsViewModel("p", machine);
        vm.Name = "My plan";
        vm.Arguments = "/x";
        vm.Name = "  ";
        Assert.Equal("Enter a name.", vm.Error);
        vm.Target = "javascript:1";
        Assert.NotNull(vm.Error);
        var pin = Assert.Single(machine.Current.Pins);
        Assert.Equal(("My plan", "/x", @"C:\plan.txt"), (pin.Name, pin.Arguments, pin.Target));
        vm.Target = "https://example.com";
        Assert.Null(vm.Error);
        Assert.Equal(PinKind.Link, machine.Current.Pins[0].Kind);
        Assert.Equal("My plan", machine.Current.Pins[0].Name);
    }

    [Fact]
    public void Opening_settings_twice_for_one_app_reuses_the_window()
    {
        var made = new List<FakeWindow>();
        var service = new WindowService(key => { made.Add(new(key)); return made[^1]; });
        service.OpenAppSettings("clock");
        service.OpenAppSettings("clock");
        service.OpenAppSettings("timer");
        Assert.Equal(["app:clock", "app:timer"], made.Select(w => w.Key));
        Assert.Equal(2, made[0].Shown);
        made[0].Close();
        service.OpenAppSettings("clock");
        Assert.Equal(3, made.Count);
    }

    private sealed class FakeWindow(string key) : IDeckWindow
    {
        public string Key => key;
        public int Shown { get; private set; }
        public event EventHandler? Closed;
        public void ShowInFront() => Shown++;
        public bool IsClosed { get; private set; }

        public void Close()
        {
            IsClosed = true;
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    [Fact]
    public void Pill_choices_are_saved()
    {
        var settings = new SettingsViewModel(machine, appearance, catalog, shortcuts, windows, [Main]);
        Assert.Equal((true, "Top"), (settings.Pill, settings.PillPlace));
        (settings.Pill, settings.PillMusic, settings.PillVolume, settings.PillTucks, settings.PillPlace) = (false, false, false, false, "Bottom");
        Assert.Equal(appearance.Current with { Pill = false, PillMusic = false, PillVolume = false, PillTucks = false, PillAtBottom = true }, appearance.Current);
        Assert.Equal("Bottom", settings.PillPlace);
    }

    [Fact]
    public async Task An_app_with_a_newer_build_offers_an_update_that_opens_the_review()
    {
        var zip = System.Text.Encoding.UTF8.GetBytes("zip");
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(zip));
        var list = $$"""{ "builds": [ { "id": "timer", "name": "Timer", "type": "window", "version": "1.1.0", "file": "https://example.com/t.zip", "sha256": "{{hash}}" } ] }""";
        var updates = new AppUpdates(
            () => [AppManifest.Parse("""{ "manifestVersion": 1, "id": "timer", "name": "Timer", "version": "1.0.0", "type": "window", "entry": "t.exe" }""", out _)!],
            () => ["https://example.com/builds.json"],
            at => Task.FromResult(at.EndsWith(".zip", StringComparison.Ordinal) ? zip : System.Text.Encoding.UTF8.GetBytes(list)),
            folder["downloads"], "0.11.0", null);
        var settings = new SettingsViewModel(machine, appearance, catalog, shortcuts, windows, [Main], updates: updates);
        var row = settings.Apps.Single(r => r.Id == "timer");
        Assert.Null(row.UpdateText);

        await updates.CheckAsync();
        Assert.Equal("Update to 1.1.0", row.UpdateText);
        await row.UpdateCommand.ExecuteAsync(null);
        Assert.Equal($"add:{Path.Combine(folder["downloads"], "timer-1.1.0.zip")}", windows.Opened[^1]);
    }

    [Fact]
    public void Extra_builds_lists_are_kept_one_a_line()
    {
        var settings = new SettingsViewModel(machine, appearance, catalog, shortcuts, windows, [Main]);
        settings.AppLists = "  D:\\OneDrive\\builds.json \n\n https://example.com/builds.json\n";
        Assert.Equal([@"D:\OneDrive\builds.json", "https://example.com/builds.json"], machine.Current.AppLists);
        Assert.Equal("D:\\OneDrive\\builds.json\r\nhttps://example.com/builds.json", settings.AppLists);
    }
}

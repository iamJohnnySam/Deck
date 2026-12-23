using System.Windows;
using System.Windows.Threading;
using Deck.App.Platform;
using Deck.App.Themes;
using Deck.App.Toolbar;
using Deck.Core.Apps;
using Deck.Core.Settings;
using Deck.Core.Storage;

namespace Deck.App;

/// <summary>Starts Deck and connects its parts.</summary>
public sealed partial class App : Application
{
    private const string ToggleHotkey = "toolbar";
    private readonly TimeProvider clock = TimeProvider.System;
    private readonly Stack<IDisposable> disposables = [];
    private SyncRunner? sync;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // A separate data folder keeps a test copy apart from the real one, and out of Windows startup.
        var folderArgument = Array.IndexOf(e.Args, "--data-folder");
        var isTestCopy = folderArgument >= 0 && folderArgument + 1 < e.Args.Length;
        var paths = isTestCopy ? new DeckPaths(Path.GetFullPath(e.Args[folderArgument + 1])) : DeckPaths.Default;

        var instance = new SingleInstance(paths.Root);
        disposables.Push(instance);
        if (!instance.IsFirst)
        {
            instance.SignalFirst();
            Shutdown();
            return;
        }

        var log = new Log(paths.Logs);
        DispatcherUnhandledException += (_, problem) =>
        {
            log.Error("Unexpected problem", problem.Exception);
            problem.Handled = true;
        };

        var machineStore = new JsonFileStore(paths.Root, clock);
        var dataStore = new JsonFileStore(paths.Data, clock);
        var machine = new LiveSettings<MachineSettings>(machineStore, "machine.json");
        if (isTestCopy && machine.Current.SaveFolder == MachineSettings.DefaultSaveFolder)
            machine.Update(m => m with { SaveFolder = Path.Combine(paths.Root, "save-folder"), StartWithWindows = false });
        var appearance = new LiveSettings<AppearanceSettings>(dataStore, "appearance.json");
        var appSettings = new AppSettingsRegistry(dataStore, new JsonFileStore(paths.AppsLocal, clock));

        sync = new SyncRunner(new SaveFolderSync(paths.Data, paths.Baseline, clock), machine, log);
        dataStore.Saved += _ => sync.RequestSoon();
        sync.Finished += report =>
        {
            if (report.UpdatedLocally.Contains("appearance.json"))
                appearance.Reload();
            appSettings.Reload(report.UpdatedLocally);
        };

        disposables.Push(new ThemeService(this, appearance));
        var monitors = new MonitorService();
        disposables.Push(monitors);
        var hotkeys = new HotkeyService();
        disposables.Push(hotkeys);

        var catalog = new AppCatalog([], machine);
        var viewModel = new ToolbarViewModel(catalog, appSettings, machine, new ItemLauncher(), new NoWindows());
        var window = new ToolbarWindow(viewModel, appearance);
        var controller = new ToolbarController(monitors, new PointerService(), new FullScreenDetector(), window, machine);

        var started = clock.GetTimestamp();
        TimeSpan Now() => clock.GetElapsedTime(started);
        void Toggle() => controller.Toggle(Now());
        void Open()
        {
            if (!controller.IsOpen)
                Toggle();
        }

        window.EscapePressed += controller.Close;
        window.Deactivated += (_, _) => controller.FocusLost();
        window.MenuOpenChanged += open => controller.MenuOpen = open;
        viewModel.CloseRequested += () =>
        {
            if (!controller.KeepOpen)
                controller.Close();
        };
        viewModel.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(ToolbarViewModel.KeepOpen))
                controller.KeepOpen = viewModel.KeepOpen;
        };

        var tray = new TrayIcon(Open, () => { }, paused => controller.TriggerPaused = paused, Shutdown);
        disposables.Push(tray);
        instance.OnSignal(() => Dispatcher.BeginInvoke(Open));

        if (!Shortcut.TryParse(machine.Current.ToggleShortcut, out var shortcut) || !hotkeys.TryRegister(ToggleHotkey, shortcut, Toggle))
            tray.Notify("Deck shortcut unavailable", $"{machine.Current.ToggleShortcut} is used by another program. Choose another in Settings.");
        if ((machine.DamagedCopyPath ?? appearance.DamagedCopyPath) is { } damaged)
            tray.Notify("Some Deck settings could not be read", $"Defaults are in use. The damaged file was kept as {Path.GetFileName(damaged)}.");
        if (!isTestCopy)
            StartupService.Apply(machine.Current.StartWithWindows);

        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) => controller.Tick(Now());
        timer.Start();
        _ = sync.RunAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        sync?.Finish();
        while (disposables.TryPop(out var item))
            item.Dispose();
        base.OnExit(e);
    }

    private sealed class NoWindows : IWindowService
    {
        public void OpenSettings(string? page = null) { }
        public void OpenAppSettings(string appId) { }
        public void OpenPinSettings(string pinId) { }
    }
}

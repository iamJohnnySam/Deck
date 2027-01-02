using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Deck.App.Apps;
using Deck.App.Live;
using Deck.App.Notes;
using Deck.App.Pill;
using Deck.App.Platform;
using Deck.App.Settings;
using Deck.App.Themes;
using Deck.App.Timer;
using Deck.App.Toolbar;
using Deck.App.Tools;
using Deck.App.Updates;
using Deck.Core.Apps;
using Deck.Core.GitHub;
using Deck.Core.Notes;
using Deck.Core.Pins;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Velopack;

namespace Deck.App;

/// <summary>Starts Deck and connects its parts.</summary>
public sealed partial class App : Application
{
    private readonly TimeProvider clock = TimeProvider.System;
    private readonly Stack<IDisposable> disposables = [];
    private SyncRunner? sync;
    private NotesApp? notes;
    private Log? log;
    private AppUpdates? appUpdates;

    private async Task CheckAppsAsync()
    {
        try
        {
            await appUpdates!.CheckAsync();
        }
        catch (Exception e)
        {
            log?.Error("Could not look for app updates", e);
        }
    }

    [STAThread]
    private static void Main()
    {
        // The installer runs Deck for a moment when it installs, updates and removes it, and this then ends the process.
        // Applying updates by itself is off, because Deck also runs beside itself, to open the toolbar or to read a secret.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ => StartupService.RemoveOwn())
            .Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            Start(e);
        }
        catch (Exception problem)
        {
            // Without this, a failed start would leave Deck running with nothing to show for it.
            log?.Error("Deck could not start", problem);
            MessageBox.Show($"Deck could not start.\n\n{problem.Message}", "Deck", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void Start(StartupEventArgs e)
    {
        // A window app asking for one of its secrets. Nothing else of Deck starts.
        var secretArgument = Array.IndexOf(e.Args, SecretCommand.Argument);
        if (secretArgument >= 0)
        {
            using var output = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false));
            Shutdown(SecretCommand.Run(
                e.Args.ElementAtOrDefault(secretArgument + 1),
                Environment.GetEnvironmentVariable("DECK_APP_ID"),
                Environment.GetEnvironmentVariable(SecretCommand.PrefixVariable),
                prefix => new CredentialStore(prefix),
                output));
            return;
        }

        // What Deck opens starts in Deck's working folder. That must not be the program folder, or it could not be replaced or removed.
        var args = StartArguments.WithFullPaths(e.Args, Environment.CurrentDirectory);
        var toAdd = AddRequests.Value(args) is { } value ? AddRequests.Resolve(value, Environment.CurrentDirectory) : null;
        Environment.CurrentDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // A separate data folder keeps a test copy apart from the real one, and out of Windows startup.
        var folderArgument = Array.IndexOf(args, "--data-folder");
        var isTestCopy = folderArgument >= 0 && folderArgument + 1 < args.Length;
        var paths = isTestCopy ? new DeckPaths(args[folderArgument + 1]) : DeckPaths.Default;

        var instance = new SingleInstance(paths.Root);
        disposables.Push(instance);
        if (toAdd is not null)
            AddRequests.Write(paths.Root, toAdd);
        if (!instance.IsFirst)
        {
            instance.SignalFirst();
            Shutdown();
            return;
        }

        log = new Log(paths.Logs);
        DispatcherUnhandledException += (_, problem) =>
        {
            log.Error("Unexpected problem", problem.Exception);
            problem.Handled = true;
        };

        var isFirstStart = !File.Exists(Path.Combine(paths.Root, "machine.json"));
        var machineStore = new JsonFileStore(paths.Root, clock);
        var dataStore = new JsonFileStore(paths.Data, clock);
        var machine = new LiveSettings<MachineSettings>(machineStore, "machine.json");
        if (isTestCopy && machine.Current.SaveFolder == MachineSettings.DefaultSaveFolder)
            machine.Update(m => m with { SaveFolder = Path.Combine(paths.Root, "save-folder"), StartWithWindows = false });

        // A test copy can be given a folder to update from.
        var sourceArgument = isTestCopy ? Array.IndexOf(args, "--update-source") : -1;
        var updates = new UpdateService(
            new VelopackFeed(BuildInfo.Repository, sourceArgument >= 0 ? args.ElementAtOrDefault(sourceArgument + 1) : null, args),
            () => machine.Current.CheckForUpdates, Path.Combine(paths.Root, "update-tried.txt"), clock, log);
        if (updates.ApplyAtStart())
        {
            Shutdown();
            return;
        }

        var folderSync = new SaveFolderSync(paths.Data, paths.Baseline, clock, dataStore);
        dataStore.Damaged += folderSync.Forget;
        var appearance = new LiveSettings<AppearanceSettings>(dataStore, "appearance.json");
        var secretPrefix = isTestCopy ? "Deck test copy" : "Deck";
        var appSettings = new AppSettingsRegistry(dataStore, new JsonFileStore(paths.AppsLocal, clock),
            new CredentialStore(secretPrefix));

        sync = new SyncRunner(folderSync, machine, log);
        dataStore.Saved += _ => sync.RequestSoon();
        sync.Finished += report =>
        {
            if (report.UpdatedLocally.Contains("appearance.json"))
                appearance.Reload();
            appSettings.Reload(report.UpdatedLocally);
        };

        var monitors = new MonitorService();
        disposables.Push(monitors);
        var wallpaper = new Wallpaper(monitors, Dispatcher, log);
        disposables.Push(wallpaper);
        var theme = new ThemeService(this, appearance, wallpaper);
        disposables.Push(theme);
        var hotkeys = new HotkeyService();
        disposables.Push(hotkeys);

        var pointer = new PointerService();
        var stopSwitch = new StopSwitch(hotkeys, machine);
        var toolServices = new ToolServices(new Tools.Mouse(pointer), monitors, stopSwitch, clock, appSettings.For, () => new PrecisionTicker());
        TrayIcon? tray = null;
        WindowService? windows = null;
        var launcher = new ItemLauncher();
        var web = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        disposables.Push(web);
        var deviceFlow = BuildInfo.GitHubClientId.Length > 0 ? new DeviceFlow(web, BuildInfo.GitHubClientId, clock) : null;
        var signIn = new GitHubSignIn(appSettings.For(NotesApp.Description), ct => Task.Run(() => GitHubSignIn.AskCliAsync(ct), ct),
            deviceFlow is null ? null : new BrowserSignIn(deviceFlow, new CredentialStore(secretPrefix), clock));
        // Later, because the settings window that this comes from is still busy with the choice.
        signIn.BrowserAsked += () => Dispatcher.BeginInvoke(() => windows!.SignInToGitHub());
        var gitHub = new GitHubFeeds(new(web, signIn.TokenAsync, clock), signIn, Path.Combine(paths.Root, "github"), clock,
            () => TimeSpan.FromMinutes(appSettings.For(NotesApp.Description).Get<double>("refresh")));
        notes = new NotesApp(new(
            new NoteStore(dataStore, folderSync, paths.Data, clock),
            new(machineStore, "notes-layout.json"),
            monitors, pointer, clock, gitHub,
            address => OpenLink("The issue", address),
            appSettings.For,
            (model, app) => new NoteWindow(model, app, theme, () => windows!.OpenAppSettings(app.Descriptor.Id), SignIn),
            (title, text) => tray!.Tell(title, text),
            (title, text) => tray!.Notify(title, text)));
        sync.Finished += notes.AfterSync;
        var timerApp = new TimerApp(clock, appSettings.For, Chime.Ring);
        var clockApp = new ClockApp(clock, appSettings.For);
        var weatherApp = new WeatherApp(new(web), new(machineStore, "weather.json"), clock, appSettings.For);
        var systemApp = new SystemApp(new SystemMeter(), appSettings.For);
        var clipboardWatch = new ClipboardWatch();
        disposables.Push(clipboardWatch);
        var clipboardApp = new ClipboardApp(clipboardWatch, appSettings.For);
        IDeckApp[] builtIn = [clockApp, weatherApp, systemApp, notes, timerApp, clipboardApp];
        var catalog = new AppCatalog(args.Contains("--sample-app") ? [.. builtIn, new SampleApp()] : builtIn, machine);
        ShortcutManager? shortcuts = null;
        AppManager? manager = null;
        windows = new WindowService(CreateWindow);
        var viewModel = new ToolbarViewModel(catalog, appSettings, machine, launcher, windows);
        var window = new ToolbarWindow(viewModel, appearance, wallpaper);
        var fullScreen = new FullScreenDetector();
        var controller = new ToolbarController(monitors, pointer, fullScreen, window, machine);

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

        shortcuts = new ShortcutManager(hotkeys, machine, catalog, Toggle, OpenApp);
        tray = new TrayIcon(Open, windows.OpenSettings, paused => controller.TriggerPaused = paused, stopSwitch.StopAll, Leave);
        disposables.Push(tray);
        var running = new RunningTools(catalog);
        var mark = new RunningMark();
        running.Changed += ShowRunning;
        monitors.Changed += ShowRunning;
        var music = new WindowsMusic(log);
        var volume = new WindowsVolume(log);
        disposables.Push(volume);
        var pill = new PillController(
            [new ReminderCards(notes), timerApp, new VolumeCards(volume, () => appearance.Current.PillVolume), new ToolCards(catalog), new MusicCards(music, () => appearance.Current.PillMusic)],
            new PillWindow(appearance, wallpaper), monitors, pointer, fullScreen, appearance, machine);
        running.Changed += pill.Refresh;
        timerApp.PropertyChanged += (_, _) => pill.Refresh();
        timerApp.TimeIsUp += () =>
        {
            if (!appearance.Current.Pill)
                tray.Tell("Time is up", "Your timer has ended.");
        };
        catalog.Changed += () =>
        {
            if (!catalog.IsOn(TimerApp.Description.Id))
                timerApp.Reset();
            clipboardApp.Allow(catalog.IsOn(ClipboardApp.Description.Id));
        };
        clipboardApp.Allow(catalog.IsOn(ClipboardApp.Description.Id));
        appearance.Changed += () =>
        {
            pill.Refresh();
            ShowRunning();
        };
        var markSide = machine.Current.Side;
        machine.Changed += () =>
        {
            if (machine.Current.Side == markSide)
                return;
            markSide = machine.Current.Side;
            ShowRunning();
        };
        disposables.Push(new SessionWatch(running.Locked, running.Unlocked));
        var panels = new PanelServices(new PanelBrowser(Path.Combine(paths.Root, "webview")), dataStore, theme, launcher, tray.Tell, clock, log);
        var library = new AppLibrary(Path.Combine(paths.Root, "apps"));
        var programs = new WindowServices(paths.Data, paths.AppsLive, secretPrefix, () => (theme.IsDark ? "dark" : "light", theme.Accent));
        manager = new AppManager(library, catalog, appSettings, folderSync, paths, Create);

        // Newer builds of added apps, from the list in Deck's repository and then the person's own lists.
        var repositoryList = BuildInfo.Repository.Replace("https://github.com/", "https://raw.githubusercontent.com/", StringComparison.Ordinal) + "/main/modules/builds.json";
        appUpdates = new AppUpdates(() => library.All.Select(a => a.Manifest), () => [repositoryList, .. machine.Current.AppLists],
            AppUpdates.ReadAsync, Path.Combine(paths.Root, "downloads"), BuildInfo.Version, log);
        var nextAppCheck = clock.GetUtcNow() + TimeSpan.FromMinutes(1);
        var bundled = BundledModules.Add(Path.Combine(AppContext.BaseDirectory, "modules"), manager, machine);
        manager.LoadInstalled();
        if (bundled.Concat(manager.LoadProblems).ToList() is { Count: > 0 } problems)
        {
            foreach (var problem in problems)
                log.Error($"App not loaded: {problem}");
            tray.Notify(problems.Count == 1 ? "An app could not be loaded" : "Some apps could not be loaded", string.Join(Environment.NewLine, problems));
        }
        var known = catalog.All;
        catalog.Changed += () =>
        {
            foreach (var gone in known.Except(catalog.All))
                windows.CloseFor(gone.Descriptor.Id);
            known = catalog.All;
            sync.RequestSoon();
        };

        IDeckApp Create(InstalledApp added) => added.Manifest.Kind switch
        {
            AppKind.Window => new WindowApp(added, programs),
            AppKind.Module => ModuleLoader.Load(added, [toolServices, paths, catalog, log!, programs], ModuleLoader.Running),
            _ => new PanelApp(added, panels),
        };

        instance.OnSignal(() => Dispatcher.BeginInvoke(() =>
        {
            if (!TakeAddRequests())
                Open();
        }));
        TakeAddRequests();

        // Each request opens the add review; nothing is added without the person agreeing there.
        bool TakeAddRequests()
        {
            var requests = AddRequests.Take(paths.Root);
            foreach (var request in requests)
            {
                if (File.Exists(request) || Directory.Exists(request))
                    windows.AddApp(request);
                else
                    _ = AddByIdAsync(request);
            }

            return requests.Count > 0;
        }

        async Task AddByIdAsync(string id)
        {
            try
            {
                await AddAsync(id);
            }
            catch (Exception e)
            {
                log?.Error($"Could not add {id}", e);
                tray.Notify("No app was added", $"{id} could not be added. ({e.Message})");
            }
        }

        async Task AddAsync(string id)
        {
            var build = AppDescriptor.IsValidId(id) ? await appUpdates.FindAsync(id) : null;
            if (build is null)
            {
                tray.Notify("No app to add", $"No builds list has an app called {id}.");
                return;
            }

            var (path, problem) = await appUpdates.DownloadAsync(build);
            if (path is null)
                tray.Notify($"{build.Name} was not added", problem!);
            else
                windows.AddApp(path);
        }

        if (shortcuts.RegisterAll() is { Count: > 0 } unavailable)
            tray.Notify("Deck shortcut unavailable", $"{string.Join(", ", unavailable)} is used by another program. Choose another in Settings.");
        sync.Finished += report =>
        {
            if (report.DamagedCopies is [var kept, ..])
                tray.Notify("A damaged Deck file was set aside", $"It was kept as {Path.GetFileName(kept)}.");
        };
        if ((machine.DamagedCopyPath ?? appearance.DamagedCopyPath) is { } damaged)
            tray.Notify("Some Deck settings could not be read", $"Defaults are in use. The damaged file was kept as {Path.GetFileName(damaged)}.");
        updates.BecameReady += version => tray.Notify($"Deck {version} is ready", machine.Current.CheckForUpdates
            ? "It is put in place the next time Deck closes or starts. To have it now, open Settings, About and updates."
            : "To put it in place, open Settings, About and updates.");
        if (isFirstStart)
            tray.Tell("Deck is running", $"Rest the mouse on the {machine.Current.Side.ToString().ToLowerInvariant()} edge of the screen for a moment, or press {machine.Current.ToggleShortcut}.");
        if (running.StartWithDeck() is { } refused)
            tray.Notify("The mouse mover did not start", refused);
        if (!isTestCopy)
        {
            var startsWithWindows = machine.Current.StartWithWindows;
            ApplyStartup();
            machine.Changed += () =>
            {
                if (machine.Current.StartWithWindows != startsWithWindows)
                {
                    startsWithWindows = machine.Current.StartWithWindows;
                    ApplyStartup();
                }
            };

            void ApplyStartup()
            {
                try
                {
                    StartupService.Apply(startsWithWindows);
                }
                catch (Exception problem) when (problem is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    log.Error("Start with Windows", problem);
                    tray.Notify("Start with Windows could not be changed", "Another program or a policy on this PC blocked it.");
                }
            }
        }

        var saveFolder = machine.Current.SaveFolder;
        machine.Changed += () =>
        {
            if (machine.Current.SaveFolder == saveFolder)
                return;
            saveFolder = machine.Current.SaveFolder;
            _ = sync.RunAsync();
        };

        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) =>
        {
            controller.Tick(Now());
            timerApp.Tick();
            pill.Tick(Now());
        };
        timer.Start();

        // .NET remembers the time zone until told otherwise, and reminders follow the clock on the wall.
        Microsoft.Win32.SystemEvents.TimeChanged += (_, _) => TimeZoneInfo.ClearCachedData();
        var reminders = new ReminderCard(notes);
        catalog.Changed += TurnNotes;
        notes.DueChanged += ShowReminders;
        notes.DueChanged += pill.Refresh;
        TurnNotes();
        var everySecond = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        everySecond.Tick += (_, _) =>
        {
            notes.Tick();
            ShowReminders();
            updates.Tick();
            TickLive();
            if (machine.Current.CheckForUpdates && clock.GetUtcNow() >= nextAppCheck)
            {
                nextAppCheck = clock.GetUtcNow() + TimeSpan.FromDays(1);
                _ = CheckAppsAsync();
            }
        };
        TickLive();
        everySecond.Start();
        _ = sync.RunAsync();

        void TickLive()
        {
            if (catalog.IsOn(ClockApp.Description.Id))
                clockApp.Tick();
            if (catalog.IsOn(SystemApp.Description.Id))
                systemApp.Tick();
            if (catalog.IsOn(WeatherApp.Description.Id))
                _ = weatherApp.TickAsync();
        }

        void OpenLink(string name, string address)
        {
            if (launcher.Open(new("", name, PinKind.Link, address)) is { } problem)
                tray!.Notify("Deck", problem);
        }

        void SignIn()
        {
            if (signIn.PrefersBrowser)
                windows!.SignInToGitHub();
            else
                windows!.OpenAppSettings(NotesApp.Description.Id);
        }

        void Copy(string text)
        {
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Another program holds the clipboard. The code is still there to read.
            }
        }

        void TurnNotes() => notes.Turn(catalog.IsOn(notes.Descriptor.Id));

        void ShowReminders()
        {
            var main = monitors.Current.FirstOrDefault(m => m.IsPrimary);
            reminders.Show(!appearance.Current.Pill && notes.Due.Count > 0 && main is not null && !fullScreen.IsFullScreen(main), main, machine.Current.Side);
        }

        void Leave()
        {
            SaveNotes();
            updates.ApplyAtExit();
            Shutdown();
        }

        void RestartToUpdate()
        {
            SaveNotes();
            if (updates.Restart())
                Shutdown();
            else
                TurnNotes();
        }

        void SaveNotes()
        {
            while (notes.Save() is { } problem)
            {
                if (MessageBox.Show($"A note could not be saved.\n\n{problem}\n\nTry again? Choose No to exit without its last changes.",
                    "Deck", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.No)
                    break;
            }

            notes.Turn(false);
        }

        void ShowRunning()
        {
            tray.ShowRunning(running.Summary);
            mark.Say(!appearance.Current.Pill && running.Mark is { } text ? $"{text}. Press {stopSwitch.Shortcut} to stop." : null,
                monitors.Current.FirstOrDefault(m => m.IsPrimary), machine.Current.Side);
        }

        void OpenApp(string id)
        {
            Open();
            viewModel.ShowApp(id);
        }

        DeckWindow CreateWindow(string key)
        {
            DeckWindow created = key.Split(':', 2) switch
            {
                ["app", var id] => AppWindow(catalog.All.First(a => a.Descriptor.Id == id).Descriptor),
                ["pin", var id] => new PinSettingsWindow(new(id, machine)),
                ["add", var path] => new AppReviewWindow(AppReviewViewModel.ForAdding(manager!, path)),
                ["approve", var id] => new AppReviewWindow(AppReviewViewModel.ForApproval(manager!, id)),
                ["remove", var id] => new AppReviewWindow(AppReviewViewModel.ForRemoval(manager!, id)),
                ["github"] => new GitHubSignInWindow(new(deviceFlow!, signIn, BuildInfo.GitHubAppName, address => OpenLink("GitHub", address), Copy)),
                _ => MainWindow(),
            };
            if (created is AppReviewWindow && Windows.OfType<SettingsWindow>().FirstOrDefault(w => w.IsVisible) is { } behind)
            {
                created.Owner = behind;
                created.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }

            void Match() => created.MatchTitleBar(theme.IsDark);
            Match();
            theme.Applied += Match;
            created.Closed += (_, _) => theme.Applied -= Match;
            return created;
        }

        AppSettingsWindow AppWindow(AppDescriptor app) => new(new(app, appSettings.For(app), catalog, shortcuts!));

        SettingsWindow MainWindow()
        {
            var settings = new SettingsViewModel(machine, appearance, catalog, shortcuts!, windows!, monitors.Current, paths.Root, manager, stopSwitch,
                new(updates, machine, RestartToUpdate, address => OpenLink("The page", address)), theme, appUpdates);
            if (sync.Last is { } last)
                settings.ShowSync(last);
            sync.Finished += settings.ShowSync;
            var created = new SettingsWindow(settings);
            created.Closed += (_, _) => sync.Finished -= settings.ShowSync;
            return created;
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        notes?.Turn(false);
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        notes?.Turn(false);
        sync?.Finish();
        while (disposables.TryPop(out var item))
            item.Dispose();
        base.OnExit(e);
    }
}

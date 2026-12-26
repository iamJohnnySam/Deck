using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.App.Apps;
using Deck.App.Platform;
using Deck.App.Themes;
using Deck.App.Tools;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Pins;
using Deck.Core.Motion;
using Deck.Core.Settings;
using Deck.Core.Storage;

namespace Deck.App.Settings;

public sealed class MonitorRow(MonitorInfo monitor, int number, LiveSettings<MachineSettings> machine) : ObservableObject
{
    public string Name { get; } = $"Monitor {number} ({monitor.Bounds.Width} x {monitor.Bounds.Height}{(monitor.IsPrimary ? ", main" : "")})";

    public bool IsEnabled
    {
        get => !machine.Current.DisabledMonitors.Contains(monitor.Id);
        set
        {
            machine.Update(m => m with
            {
                DisabledMonitors = value ? [.. m.DisabledMonitors.Where(id => id != monitor.Id)] : [.. m.DisabledMonitors, monitor.Id],
            });
            OnPropertyChanged();
        }
    }
}

public sealed partial class AppRow(AppDescriptor app, AppCatalog catalog, IWindowService windows, AppUpdates? updates = null) : ObservableObject
{
    private AppBuild? Newer => updates?.Available.GetValueOrDefault(app.Id);

    /// <summary>The button's words when a newer build is in a builds list, otherwise null.</summary>
    public string? UpdateText => Newer is { } build ? $"Update to {build.Version}" : null;
    public bool HasUpdate => Newer is not null;

    [ObservableProperty]
    public partial string? UpdateProblem { get; private set; }

    /// <summary>Downloads the build, then shows it in the same review as adding, so nothing changes without the person.</summary>
    [RelayCommand]
    private async Task Update()
    {
        if (Newer is not { } build)
            return;
        UpdateProblem = null;
        var (path, problem) = await updates!.DownloadAsync(build);
        if (path is null)
            UpdateProblem = problem;
        else
            windows.AddApp(path);
    }

    public string Id => app.Id;
    public string Name => app.Name;

    public bool IsOn
    {
        get => catalog.IsOn(Id);
        set
        {
            if (value && NeedsApproval)
                windows.ApproveApp(Id);
            else
                catalog.SetEnabled(Id, value);
            OnPropertyChanged();
        }
    }

    public bool IsShown
    {
        get => !catalog.StateOf(Id).Hidden;
        set { catalog.SetHidden(Id, !value); OnPropertyChanged(); }
    }

    public bool IsAdded => app.Kind != AppKind.BuiltIn;
    public bool NeedsApproval => catalog.NeedsApproval(Id);
    public string? About => app.About;

    public void Refresh() => OnPropertyChanged(string.Empty);

    [RelayCommand]
    private void Remove() => windows.RemoveApp(Id);

    [RelayCommand]
    private void OpenSettings() => windows.OpenAppSettings(Id);
}

public sealed partial class PinRow(PinnedItem pin, LiveSettings<MachineSettings> machine, IWindowService windows)
{
    public string Name => pin.Name;
    public string Target => pin.Target;

    [RelayCommand]
    private void OpenSettings() => windows.OpenPinSettings(pin.Id);

    [RelayCommand]
    private void Unpin() => machine.Update(m => m with { Pins = [.. m.Pins.Where(p => p.Id != pin.Id)] });
}

/// <summary>Deck-wide settings. Every change is saved and applied as it is made.</summary>
public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly LiveSettings<MachineSettings> machine;
    private readonly LiveSettings<AppearanceSettings> appearance;
    private readonly ShortcutManager shortcuts;
    private readonly IWindowService windows;
    private readonly string? workingCopy;
    private readonly AppCatalog catalog;
    private readonly AppManager? manager;
    private readonly StopSwitch? stop;
    private readonly ThemeService? look;
    private readonly AppUpdates? updates;
    private IReadOnlyList<IDeckApp> listedApps = [];

    public SettingsViewModel(
        LiveSettings<MachineSettings> machine,
        LiveSettings<AppearanceSettings> appearance,
        AppCatalog catalog,
        ShortcutManager shortcuts,
        IWindowService windows,
        IReadOnlyList<MonitorInfo> monitors,
        string? workingCopy = null,
        AppManager? manager = null,
        StopSwitch? stop = null,
        AboutViewModel? about = null,
        ThemeService? look = null,
        AppUpdates? updates = null)
    {
        this.updates = updates;
        if (updates is not null)
            updates.Changed += ListApps;
        this.look = look;
        if (look is not null)
            look.Applied += RefreshAll;
        About = about;
        (this.machine, this.appearance, this.shortcuts, this.windows, this.workingCopy) = (machine, appearance, shortcuts, windows, workingCopy);
        Monitors = [.. monitors.Select((m, i) => new MonitorRow(m, i + 1, machine))];
        this.catalog = catalog;
        this.manager = manager;
        this.stop = stop;
        ListApps();
        catalog.Changed += ListApps;
        machine.Changed += RefreshAll;
        appearance.Changed += RefreshAll;
    }

    public AboutViewModel? About { get; }

    /// <summary>Extra builds lists, one a line.</summary>
    public string AppLists
    {
        get => string.Join(Environment.NewLine, machine.Current.AppLists);
        set => machine.Update(m => m with { AppLists = [.. value.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)] });
    }

    public static IReadOnlyList<string> AccentPresets { get; } =
        [AppearanceSettings.DefaultAccent, "#D4202E", "#0F8A7E", "#7A5FC8", "#C0436E", "#2B8A55", "#B26A00", "#55595F"];

    public IReadOnlyList<ThemeChoice> Themes { get; } = Enum.GetValues<ThemeChoice>();
    public IReadOnlyList<Side> Sides { get; } = Enum.GetValues<Side>();
    public IReadOnlyList<MonitorRow> Monitors { get; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasApps))]
    public partial IReadOnlyList<AppRow> Apps { get; private set; } = [];

    public bool HasApps => Apps.Count > 0;

    public string? UnreadableApps => manager?.Unreadable is { Count: > 0 } names
        ? $"These added apps are damaged: {string.Join(", ", names)}. Add them again to repair them."
        : null;

    public void AddApp(string path) => windows.AddApp(path);
    public IReadOnlyList<PinRow> Pins => [.. machine.Current.Pins.Select(p => new PinRow(p, machine, windows))];
    public bool HasPins => machine.Current.Pins.Count > 0;

    public ThemeChoice Theme
    {
        get => appearance.Current.Theme;
        set => appearance.Update(a => a with { Theme = value });
    }

    public IReadOnlyList<ColourTheme> ColourThemes => [.. ColourTheme.All.Select(Shown)];

    public ColourTheme ColourTheme
    {
        get => Shown(ColourTheme.Find(appearance.Current.ColourTheme));
        set
        {
            // The list clears its choice for a moment when it is drawn again.
            if (value is null || value.Id == appearance.Current.ColourTheme)
                return;
            (unfinishedAccent, AccentError) = (null, null);
            appearance.Update(a => a with { ColourTheme = value.Id, Accent = ColourTheme.Find(value.Id).Accent });
        }
    }

    private string? unfinishedAccent;

    public string Accent
    {
        get => unfinishedAccent ?? look?.Accent ?? appearance.Current.Accent;
        set
        {
            AccentError = AppearanceSettings.HexColour().IsMatch(value) ? null : "Enter a colour such as #4F7CAC.";
            unfinishedAccent = AccentError is null ? null : value;
            if (AccentError is null)
                appearance.Update(a => a with { Accent = value });
        }
    }

    [ObservableProperty]
    public partial string? AccentError { get; private set; }

    public double OpacityPercent
    {
        get => Math.Round(appearance.Current.Opacity * 100);
        set => appearance.Update(a => a with { Opacity = value / 100 });
    }

    public bool Animate
    {
        get => appearance.Current.Animate;
        set => appearance.Update(a => a with { Animate = value });
    }

    public bool Glass
    {
        get => appearance.Current.Glass;
        set => appearance.Update(a => a with { Glass = value });
    }

    public IReadOnlyList<MotionFeel> Feels { get; } = Enum.GetValues<MotionFeel>();
    public IReadOnlyList<MotionSpeed> Speeds { get; } = Enum.GetValues<MotionSpeed>();

    public MotionFeel Feel
    {
        get => appearance.Current.Feel;
        set => appearance.Update(a => a with { Feel = value });
    }

    public MotionSpeed Speed
    {
        get => appearance.Current.Speed;
        set => appearance.Update(a => a with { Speed = value });
    }

    public bool Pill
    {
        get => appearance.Current.Pill;
        set => appearance.Update(a => a with { Pill = value });
    }

    public bool PillMusic
    {
        get => appearance.Current.PillMusic;
        set => appearance.Update(a => a with { PillMusic = value });
    }

    public bool PillVolume
    {
        get => appearance.Current.PillVolume;
        set => appearance.Update(a => a with { PillVolume = value });
    }

    public bool PillTucks
    {
        get => appearance.Current.PillTucks;
        set => appearance.Update(a => a with { PillTucks = value });
    }

    public IReadOnlyList<string> PillPlaces { get; } = ["Top", "Bottom"];

    public string PillPlace
    {
        get => PillPlaces[appearance.Current.PillAtBottom ? 1 : 0];
        set => appearance.Update(a => a with { PillAtBottom = value == PillPlaces[1] });
    }

    public int IconSize
    {
        get => appearance.Current.IconSize;
        set => appearance.Update(a => a with { IconSize = value });
    }

    public Side Side
    {
        get => machine.Current.Side;
        set => machine.Update(m => m with { Side = value });
    }

    public int DwellMs
    {
        get => machine.Current.DwellMs;
        set => machine.Update(m => m with { DwellMs = value });
    }

    public int CloseDelayMs
    {
        get => machine.Current.CloseDelayMs;
        set => machine.Update(m => m with { CloseDelayMs = value });
    }

    public double ZoneStartPercent
    {
        get => Math.Round(machine.Current.ZoneStart * 100);
        set => machine.Update(m => m with { ZoneStart = value / 100 });
    }

    public double ZoneEndPercent
    {
        get => Math.Round(machine.Current.ZoneEnd * 100);
        set => machine.Update(m => m with { ZoneEnd = value / 100 });
    }

    public string ToggleShortcut
    {
        get => machine.Current.ToggleShortcut;
        set
        {
            ShortcutError = shortcuts.SetToolbar(value);
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial string? ShortcutError { get; private set; }

    public string StopShortcut
    {
        get => machine.Current.StopShortcut;
        set
        {
            StopShortcutError = stop?.Change(value);
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial string? StopShortcutError { get; private set; }

    public bool StartWithWindows
    {
        get => machine.Current.StartWithWindows;
        set => machine.Update(m => m with { StartWithWindows = value });
    }

    public string SaveFolder
    {
        get => machine.Current.SaveFolder;
        set
        {
            if (value.Equals(SaveFolder, StringComparison.OrdinalIgnoreCase))
                return;
            var problem = !Path.IsPathFullyQualified(value) ? "Choose a full folder path."
                : IsInsideWorkingCopy(value) ? "Deck keeps its working copy there. Choose another folder."
                : null;
            if (problem is null)
                machine.Update(m => m with { SaveFolder = value });
            SaveFolderNote = problem ?? "Your data is being copied here. The old folder is left as it is.";
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial string? SaveFolderNote { get; private set; }

    [ObservableProperty]
    public partial string SyncText { get; private set; } = "Checking this folder...";

    public void ShowSync(SyncReport report)
    {
        var text = report.State switch
        {
            SyncState.UpToDate => "Everything is saved to this folder.",
            SyncState.FolderUnavailable => "This folder is not available right now. Changes are kept on this PC and sent when it returns.",
            _ => $"Some files could not be saved: {report.Error}",
        };
        if (report.ConflictCopies.Count > 0)
            text += $" Two PCs changed the same file, so the other version was kept as {string.Join(", ", report.ConflictCopies.Select(Path.GetFileName))}.";
        SyncText = text;
    }

    public void Dispose()
    {
        About?.Dispose();
        catalog.Changed -= ListApps;
        machine.Changed -= RefreshAll;
        appearance.Changed -= RefreshAll;
        if (look is not null)
            look.Applied -= RefreshAll;
        if (updates is not null)
            updates.Changed -= ListApps;
    }

    [RelayCommand]
    private void ChooseAccent(string colour) => Accent = colour;

    /// <summary>Builds new rows only when the apps differ, so using a check box does not lose keyboard focus.</summary>
    private void ListApps()
    {
        if (listedApps.SequenceEqual(catalog.All))
        {
            foreach (var row in Apps)
                row.Refresh();
            return;
        }

        listedApps = catalog.All;
        OnPropertyChanged(nameof(UnreadableApps));
        Apps = [.. listedApps.Select(a => new AppRow(a.Descriptor, catalog, windows, updates))];
    }

    private ColourTheme Shown(ColourTheme theme) => look?.Resolve(theme) ?? theme;

    private void RefreshAll() => OnPropertyChanged(string.Empty);

    private bool IsInsideWorkingCopy(string folder)
    {
        if (workingCopy is null)
            return false;
        var relative = Path.GetRelativePath(workingCopy, folder);
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
    }
}

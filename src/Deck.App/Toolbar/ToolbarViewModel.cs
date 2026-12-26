using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.Pins;
using Deck.Core.Settings;

namespace Deck.App.Toolbar;

/// <summary>One icon on the strip.</summary>
public sealed partial class StripItem(string id, string name, string? glyph, PinnedItem? pin, IReadOnlyList<MenuEntry> menu, string? picture = null) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;

    /// <summary>A character from the Windows icon font, or null to show the pin's own icon.</summary>
    public string? Glyph { get; } = glyph;

    /// <summary>An added app's own picture file.</summary>
    public string? Picture { get; } = picture;

    public PinnedItem? Pin { get; } = pin;
    public IReadOnlyList<MenuEntry> Menu { get; } = menu;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tip))]
    public partial bool IsMissing { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tip))]
    public partial bool IsRunning { get; set; }

    /// <summary>What a live app shows in place of its icon.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReading))]
    public partial string? Reading { get; set; }

    [ObservableProperty]
    public partial string? Sign { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tip))]
    public partial string? InWords { get; set; }

    public bool HasReading => Reading is not null;

    public string Tip => IsMissing ? $"{Name} (Not found)" : IsRunning ? $"{Name} (Running)" : InWords is null ? Name : $"{Name}: {InWords}";

    /// <summary>Takes over what a live app says now. A picture that the user picked stays instead.</summary>
    public void Read(ILiveApp app, bool hasOwnIcon) =>
        (Reading, Sign, InWords) = (hasOwnIcon ? null : app.Reading, app.Sign, app.InWords);
}

/// <summary>What the toolbar shows and what its icons do.</summary>
public sealed partial class ToolbarViewModel : ObservableObject
{
    private readonly AppCatalog catalog;
    private readonly AppSettingsRegistry appSettings;
    private readonly LiveSettings<MachineSettings> machine;
    private readonly IItemLauncher launcher;
    private readonly IWindowService windows;
    private readonly Dictionary<string, (IDeckApp App, object View)> panels = [];
    private string? selectedApp;

    public ToolbarViewModel(
        AppCatalog catalog,
        AppSettingsRegistry appSettings,
        LiveSettings<MachineSettings> machine,
        IItemLauncher launcher,
        IWindowService windows)
    {
        (this.catalog, this.appSettings, this.machine, this.launcher, this.windows) = (catalog, appSettings, machine, launcher, windows);
        machine.Changed += Refresh;
        catalog.Changed += Refresh;
        foreach (var app in catalog.All.Where(a => a is IRunningApp))
        {
            ((IRunningApp)app).PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(IRunningApp.IsRunning) && Apps.FirstOrDefault(i => i.Id == app.Descriptor.Id) is { } item)
                    item.IsRunning = ((IRunningApp)app).IsRunning;
            };
        }

        foreach (var app in catalog.All.Where(a => a is ILiveApp))
        {
            ((ILiveApp)app).PropertyChanged += (_, change) =>
            {
                if (change.PropertyName is nameof(ILiveApp.Reading) or nameof(ILiveApp.Sign) or nameof(ILiveApp.InWords)
                    && Live.FirstOrDefault(i => i.Id == app.Descriptor.Id) is { } item)
                    item.Read((ILiveApp)app, HasOwnIcon(app));
            };
        }

        Refresh();
    }

    /// <summary>Apps that show a value, on an island of their own.</summary>
    public ObservableCollection<StripItem> Live { get; } = [];
    public ObservableCollection<StripItem> Apps { get; } = [];
    public ObservableCollection<StripItem> Pins { get; } = [];

    /// <summary>The open app's view, or null when only the strip shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanelOpen))]
    public partial object? Panel { get; set; }

    [ObservableProperty]
    public partial string? PanelTitle { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanelOpen))]
    public partial string? Message { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanelOpen))]
    public partial bool IsAddingPin { get; set; }

    [ObservableProperty]
    public partial string NewPin { get; set; } = "";

    [ObservableProperty]
    public partial bool KeepOpen { get; set; }

    public bool IsPanelOpen => Panel is not null || Message is not null || IsAddingPin;

    public event Action? CloseRequested;

    public void ActivateApp(string id)
    {
        var reopening = selectedApp == id && Panel is not null;
        ClosePanel();
        if (reopening || catalog.Visible.FirstOrDefault(a => a.Descriptor.Id == id) is not { } app)
            return;

        try
        {
            if (app is ILaunchedApp program)
            {
                Start(program, app, null);
                return;
            }

            if (!panels.TryGetValue(id, out var panel))
                panels[id] = panel = (app, app.CreatePanel(appSettings.For(app.Descriptor)));
            (Panel, PanelTitle, selectedApp) = (panel.View, app.Descriptor.Name, id);
            MarkSelected();
        }
        catch (Exception e)
        {
            // An app's own fault must never take Deck down with it.
            Message = $"{app.Descriptor.Name} could not open: {e.Message}";
        }
    }

    public void ActivatePin(string id) => UsePin(id, launcher.Open);

    public void RunMenu(StripItem item, MenuEntry entry)
    {
        switch (entry.Command)
        {
            case MenuCommand.Open when item.Pin is not null: ActivatePin(item.Id); break;
            case MenuCommand.Open: ShowApp(item.Id); break;
            case MenuCommand.Action: InvokeAction(item.Id, entry.ActionId!); break;
            case MenuCommand.Settings when item.Pin is not null: windows.OpenPinSettings(item.Id); break;
            case MenuCommand.Settings: windows.OpenAppSettings(item.Id); break;
            case MenuCommand.Hide: catalog.SetHidden(item.Id, true); break;
            case MenuCommand.TurnOff: catalog.SetEnabled(item.Id, false); break;
            case MenuCommand.Remove: windows.RemoveApp(item.Id); break;
            case MenuCommand.OpenLocation: UsePin(item.Id, launcher.OpenLocation); break;
            case MenuCommand.Unpin: machine.Update(m => m with { Pins = [.. m.Pins.Where(p => p.Id != item.Id)] }); break;
        }
    }

    public bool AddPin(string input)
    {
        if (!PinList.TryAdd(machine.Current.Pins, input, out var pins, out var error))
        {
            Message = error;
            return false;
        }

        Message = null;
        machine.Update(m => m with { Pins = pins });
        return true;
    }

    public void MovePin(string id, int index) =>
        machine.Update(m => m with { Pins = PinList.Move(m.Pins, id, index) });

    /// <summary>Looks for missing targets away from the UI thread, because a network path can be slow.</summary>
    public async Task CheckPinsAsync()
    {
        var pins = machine.Current.Pins;
        var missing = await Task.Run(() => pins.Where(PinList.IsMissing).Select(p => p.Id).ToHashSet());
        foreach (var item in Pins)
            item.IsMissing = missing.Contains(item.Id);
    }

    [RelayCommand]
    public void ClosePanel()
    {
        (Panel, PanelTitle, Message, selectedApp) = (null, null, null, null);
        IsAddingPin = false;
        MarkSelected();
    }

    [RelayCommand]
    private void ShowAddPin()
    {
        if (IsAddingPin)
            return;
        ClosePanel();
        (NewPin, IsAddingPin, PanelTitle) = ("", true, "Pin an item");
    }

    /// <summary>Pins an item picked in a file window. Returns false, with a message showing, when it cannot be pinned.</summary>
    public bool PinChosen(string path)
    {
        NewPin = path;
        ConfirmNewPin();
        return !IsAddingPin;
    }

    [RelayCommand]
    private void ConfirmNewPin()
    {
        if (AddPin(NewPin))
            ClosePanel();
    }

    [RelayCommand]
    private void OpenSettings() => windows.OpenSettings();

    /// <summary>Opens an app, leaving it open if it already is.</summary>
    public void ShowApp(string id)
    {
        if (selectedApp != id || Panel is null)
            ActivateApp(id);
    }

    private void InvokeAction(string appId, string actionId)
    {
        if (catalog.Visible.FirstOrDefault(a => a.Descriptor.Id == appId) is not { } app)
            return;

        // A panel app does its work in its page, so the page must be there first.
        if (app.Descriptor.Kind == AppKind.Panel)
            ShowApp(appId);
        try
        {
            if (app is ILaunchedApp program)
                Start(program, app, actionId);
            else
                app.Invoke(actionId);
        }
        catch (Exception e)
        {
            Message = $"{app.Descriptor.Name} could not do that: {e.Message}";
        }
    }

    private void Start(ILaunchedApp program, IDeckApp app, string? actionId)
    {
        ClosePanel();
        Message = program.Launch(appSettings.For(app.Descriptor), actionId);
        if (Message is null)
            CloseRequested?.Invoke();
    }

    private void UsePin(string id, Func<PinnedItem, string?> use)
    {
        if (machine.Current.Pins.FirstOrDefault(p => p.Id == id) is not { } pin)
            return;

        ClosePanel();
        var item = Pins.First(p => p.Id == id);
        if (item.IsMissing && PinList.IsMissing(pin))
        {
            Message = $"{pin.Name} was not found. It may have been moved or deleted.";
            return;
        }

        item.IsMissing = false;
        Message = use(pin);
        if (Message is null)
            CloseRequested?.Invoke();
    }

    /// <summary>Closes the views of apps that were hidden, turned off, updated or removed.</summary>
    private void DropOldPanels(IReadOnlyList<IDeckApp> visible)
    {
        foreach (var (id, (app, view)) in panels.Where(p => !visible.Contains(p.Value.App)).ToList())
        {
            if (selectedApp == id)
                ClosePanel();
            panels.Remove(id);
            (view as IDisposable)?.Dispose();
        }
    }

    private void MarkSelected()
    {
        foreach (var item in Live.Concat(Apps))
            item.IsSelected = item.Id == selectedApp;
    }

    private void Refresh()
    {
        var visible = catalog.Visible;
        DropOldPanels(visible);
        Replace(Live, visible.Where(a => a is ILiveApp).Select(ItemFor));
        Replace(Apps, visible.Where(a => a is not ILiveApp).Select(ItemFor));
        foreach (var app in visible.Where(a => a is ILiveApp))
            Live.First(i => i.Id == app.Descriptor.Id).Read((ILiveApp)app, HasOwnIcon(app));
        Replace(Pins, machine.Current.Pins.Select(p => new StripItem(
            p.Id, p.Name, p.Icon ?? (p.Kind == PinKind.Link ? "\uE71B" : null), p, AppMenu.For(p))));
        MarkSelected();

        StripItem ItemFor(IDeckApp a) => new(
            a.Descriptor.Id,
            a.Descriptor.Name,
            catalog.StateOf(a.Descriptor.Id).Icon ?? (a.Descriptor.IconFile is null ? a.Descriptor.Icon : null),
            null,
            AppMenu.For(a.Descriptor),
            catalog.StateOf(a.Descriptor.Id).Icon is null ? a.Descriptor.IconFile : null) { IsRunning = a is IRunningApp { IsRunning: true } };
    }

    private bool HasOwnIcon(IDeckApp app) => catalog.StateOf(app.Descriptor.Id).Icon is not null;

    /// <summary>Changes only what differs, so keyboard focus survives unrelated settings changes.</summary>
    private static void Replace(ObservableCollection<StripItem> items, IEnumerable<StripItem> wanted)
    {
        var index = 0;
        foreach (var item in wanted)
        {
            if (index < items.Count && Same(items[index], item))
            {
                index++;
                continue;
            }

            item.IsMissing = items.FirstOrDefault(i => i.Id == item.Id)?.IsMissing ?? false;
            if (index < items.Count)
                items[index] = item;
            else
                items.Add(item);
            index++;
        }

        while (items.Count > index)
            items.RemoveAt(items.Count - 1);

        static bool Same(StripItem a, StripItem b) => (a.Id, a.Name, a.Glyph, a.Pin, a.Picture) == (b.Id, b.Name, b.Glyph, b.Pin, b.Picture)
            && a.Menu.SequenceEqual(b.Menu);
    }
}

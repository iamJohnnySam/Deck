using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.Settings;

namespace Deck.App.Settings;

/// <summary>Keeps the registered shortcuts in step with the settings.</summary>
public sealed class ShortcutManager
{
    private const string Toolbar = "toolbar";
    private readonly IHotkeyService hotkeys;
    private readonly LiveSettings<MachineSettings> machine;
    private readonly AppCatalog catalog;
    private readonly Action toggleToolbar;
    private readonly Action<string> openApp;
    private HashSet<string> known = [];

    public ShortcutManager(IHotkeyService hotkeys, LiveSettings<MachineSettings> machine, AppCatalog catalog, Action toggleToolbar, Action<string> openApp)
    {
        (this.hotkeys, this.machine, this.catalog, this.toggleToolbar, this.openApp) = (hotkeys, machine, catalog, toggleToolbar, openApp);
        catalog.Changed += () => RegisterApps();
    }

    /// <summary>Returns the shortcuts that another program already holds.</summary>
    public IReadOnlyList<string> RegisterAll()
    {
        List<string> unavailable = [];
        var toolbar = machine.Current.ToggleShortcut;
        if (Register(Toolbar, toolbar, toggleToolbar) is not null)
            unavailable.Add(toolbar);
        unavailable.AddRange(RegisterApps());
        return unavailable;
    }

    /// <summary>Returns a message for the user, or null when the change was made.</summary>
    public string? SetToolbar(string text)
    {
        var error = Register(Toolbar, text, toggleToolbar);
        if (error is null)
            machine.Update(m => m with { ToggleShortcut = text });
        return error;
    }

    /// <summary>An empty text removes the app's shortcut.</summary>
    public string? SetApp(string id, string text)
    {
        if (text.Length > 0 && Register(Key(id), text, () => openApp(id)) is { } error)
            return error;
        if (text.Length == 0)
            hotkeys.Unregister(Key(id));
        catalog.Update(id, s => s with { Shortcut = text.Length == 0 ? null : text });
        return null;
    }

    private static string Key(string appId) => $"app:{appId}";

    private List<string> RegisterApps()
    {
        List<string> unavailable = [];
        var visible = catalog.Visible.Select(a => a.Descriptor.Id).ToHashSet();
        var all = catalog.All.Select(a => a.Descriptor.Id).ToHashSet();
        foreach (var gone in known.Except(all))
            hotkeys.Unregister(Key(gone));
        known = all;
        foreach (var id in all)
        {
            if (visible.Contains(id) && catalog.StateOf(id).Shortcut is { } shortcut)
            {
                if (Register(Key(id), shortcut, () => openApp(id)) is not null)
                    unavailable.Add(shortcut);
            }
            else
            {
                hotkeys.Unregister(Key(id));
            }
        }

        return unavailable;
    }

    private string? Register(string key, string text, Action action)
    {
        if (!Shortcut.TryParse(text, out var shortcut))
            return "Use Ctrl, Alt or Win with another key.";
        // It is only held while a tool runs, so Windows would not refuse it here.
        if (Shortcut.TryParse(machine.Current.StopShortcut, out var stop) && stop == shortcut)
            return $"{shortcut} stops Deck's running tools. Choose another.";
        return hotkeys.TryRegister(key, shortcut, action) ? null : $"{shortcut} is already in use. Choose another.";
    }
}

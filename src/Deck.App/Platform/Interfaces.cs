using Deck.Core.Edge;
using Deck.Core.Settings;

namespace Deck.App.Platform;

public interface IMonitorService
{
    IReadOnlyList<MonitorInfo> Current { get; }
    event Action? Changed;
}

public interface IPointerService
{
    /// <summary>In physical pixels.</summary>
    PixelPoint Position { get; }
    bool AnyButtonDown { get; }
}

public interface IFullScreenDetector
{
    bool IsFullScreen(MonitorInfo monitor);
}

public interface IHotkeyService
{
    /// <summary>Replaces the shortcut for this id. On failure the previous one stays registered.</summary>
    bool TryRegister(string id, Shortcut shortcut, Action action);
    void Unregister(string id);
}

public interface IItemLauncher
{
    /// <summary>Returns a message for the user when the item could not be opened.</summary>
    string? Open(Deck.Core.Pins.PinnedItem pin);
    string? OpenLocation(Deck.Core.Pins.PinnedItem pin);
}

public interface IWindowService
{
    void OpenSettings();
    void OpenAppSettings(string appId);
    void OpenPinSettings(string pinId);

    /// <summary>Shows what an app from a folder or zip would do, before anything is installed.</summary>
    void AddApp(string path);
    void ApproveApp(string appId);
    void RemoveApp(string appId);
}

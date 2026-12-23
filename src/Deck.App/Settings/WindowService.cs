using Deck.App.Platform;

namespace Deck.App.Settings;

public interface IDeckWindow
{
    event EventHandler? Closed;
    void ShowInFront();
}

/// <summary>Opens settings windows, reusing one that is already open. Keys are "settings", "app:id" and "pin:id".</summary>
public sealed class WindowService(Func<string, IDeckWindow> create) : IWindowService
{
    private readonly Dictionary<string, IDeckWindow> open = [];

    public void OpenSettings() => Show("settings");
    public void OpenAppSettings(string appId) => Show($"app:{appId}");
    public void OpenPinSettings(string pinId) => Show($"pin:{pinId}");

    private void Show(string key)
    {
        if (!open.TryGetValue(key, out var window))
        {
            open[key] = window = create(key);
            window.Closed += (_, _) => open.Remove(key);
        }

        window.ShowInFront();
    }
}

using Deck.App.Platform;

namespace Deck.App.Settings;

public interface IDeckWindow
{
    event EventHandler? Closed;
    void ShowInFront();
    void Close();
}

/// <summary>Opens settings windows, reusing one that is already open. Keys are "settings", or a kind and an id such as "app:id".</summary>
public sealed class WindowService(Func<string, IDeckWindow> create) : IWindowService
{
    private readonly Dictionary<string, IDeckWindow> open = [];

    public void OpenSettings() => Show("settings");
    public void OpenAppSettings(string appId) => Show($"app:{appId}");
    public void OpenPinSettings(string pinId) => Show($"pin:{pinId}");

    public void SignInToGitHub() => Show("github");

    public void AddApp(string path) => Show($"add:{path}");
    public void ApproveApp(string appId) => Show($"approve:{appId}");
    public void RemoveApp(string appId) => Show($"remove:{appId}");

    /// <summary>Closes windows that show an app as it was before it changed or went away.</summary>
    public void CloseFor(string appId)
    {
        foreach (var key in new[] { $"app:{appId}", $"approve:{appId}" })
        {
            if (open.TryGetValue(key, out var window))
                window.Close();
        }
    }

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

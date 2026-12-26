using Deck.App.Platform;
using Deck.Core.Settings;

namespace Deck.App.Tests;

public sealed class FakeHotkeys : IHotkeyService
{
    public HashSet<string> TakenByOthers { get; } = [];
    public Dictionary<string, (string Keys, Action Action)> Registered { get; } = [];

    public bool TryRegister(string id, Shortcut shortcut, Action action)
    {
        var keys = shortcut.ToString();
        if (TakenByOthers.Contains(keys) || Registered.Any(r => r.Key != id && r.Value.Keys == keys))
            return false;
        Registered[id] = (keys, action);
        return true;
    }

    public void Unregister(string id) => Registered.Remove(id);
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

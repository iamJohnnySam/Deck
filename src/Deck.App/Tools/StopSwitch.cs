using Deck.App.Platform;
using Deck.Core.Settings;

namespace Deck.App.Tools;

/// <summary>The one shortcut that stops every running tool. No tool may run without it, and it is given back when none does.</summary>
public sealed class StopSwitch(IHotkeyService hotkeys, LiveSettings<MachineSettings> machine)
{
    private const string Id = "stop";
    private readonly HashSet<Tool> running = [];

    public event Action? Changed;

    public string Shortcut => machine.Current.StopShortcut;

    /// <summary>Call before a tool starts. Returns a message for the user when it must not.</summary>
    public string? Arm(Tool tool)
    {
        if (Register(Shortcut) is not null)
            return $"{Shortcut} stops this tool, but another program is using it. Choose another stop shortcut in Settings, under Shortcuts.";
        running.Add(tool);
        return null;
    }

    public void Release(Tool tool)
    {
        running.Remove(tool);
        if (running.Count == 0)
            hotkeys.Unregister(Id);
    }

    public void StopAll()
    {
        foreach (var tool in running.ToList())
            tool.Stop();
    }

    /// <summary>Returns a message for the user, or null when the change was made.</summary>
    public string? Change(string text)
    {
        if (Register(text) is { } error)
            return error;
        if (running.Count == 0)
            hotkeys.Unregister(Id);
        machine.Update(m => m with { StopShortcut = text });
        Changed?.Invoke();
        return null;
    }

    private string? Register(string text)
    {
        if (!Core.Settings.Shortcut.TryParse(text, out var shortcut))
            return "Use Ctrl, Alt or Win with another key.";
        return hotkeys.TryRegister(Id, shortcut, StopAll) ? null : $"{shortcut} is already in use. Choose another.";
    }
}

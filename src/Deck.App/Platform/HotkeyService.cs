using System.Windows.Interop;
using Deck.Core.Settings;

namespace Deck.App.Platform;

public sealed class HotkeyService : IHotkeyService, IDisposable
{
    private sealed record Registration(int Number, Shortcut Shortcut, Action Action);

    private readonly HwndSource source;
    private readonly Dictionary<string, Registration> registrations = [];
    private int nextNumber = 1;

    public HotkeyService()
    {
        source = new HwndSource(new HwndSourceParameters("Deck shortcuts") { ParentWindow = NativeMethods.HwndMessage, WindowStyle = 0 });
        source.AddHook(OnMessage);
    }

    public bool TryRegister(string id, Shortcut shortcut, Action action)
    {
        if (registrations.TryGetValue(id, out var current) && current.Shortcut == shortcut)
        {
            registrations[id] = current with { Action = action };
            return true;
        }

        var number = nextNumber++;
        if (!NativeMethods.RegisterHotKey(source.Handle, number, (uint)shortcut.Modifiers | NativeMethods.ModNoRepeat, (uint)shortcut.VirtualKey))
            return false;

        Unregister(id);
        registrations[id] = new(number, shortcut, action);
        return true;
    }

    public void Unregister(string id)
    {
        if (registrations.Remove(id, out var registration))
            NativeMethods.UnregisterHotKey(source.Handle, registration.Number);
    }

    public void Dispose()
    {
        foreach (var id in registrations.Keys.ToList())
            Unregister(id);
        source.Dispose();
    }

    private nint OnMessage(nint window, int message, nint number, nint data, ref bool handled)
    {
        if (message == NativeMethods.WmHotkey && registrations.Values.FirstOrDefault(r => r.Number == number) is { } registration)
        {
            handled = true;
            registration.Action();
        }

        return 0;
    }
}

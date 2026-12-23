using System.Runtime.InteropServices;
using Deck.Core.Edge;
using Microsoft.Win32;

namespace Deck.App.Platform;

public sealed class MonitorService : IMonitorService, IDisposable
{
    public MonitorService()
    {
        Current = Read();
        SystemEvents.DisplaySettingsChanged += Refresh;
        SystemEvents.UserPreferenceChanged += Refresh;
    }

    public IReadOnlyList<MonitorInfo> Current { get; private set; }

    public event Action? Changed;

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= Refresh;
        SystemEvents.UserPreferenceChanged -= Refresh;
    }

    private void Refresh(object? sender, EventArgs e)
    {
        var next = Read();
        if (next.SequenceEqual(Current))
            return;
        Current = next;
        Changed?.Invoke();
    }

    private static List<MonitorInfo> Read()
    {
        var monitors = new List<MonitorInfo>();
        NativeMethods.EnumDisplayMonitors(0, 0, (nint handle, nint _, ref NativeMethods.Rect _, nint _) =>
        {
            var info = new NativeMethods.MonitorInfoEx { Size = Marshal.SizeOf<NativeMethods.MonitorInfoEx>() };
            if (NativeMethods.GetMonitorInfoW(handle, ref info))
            {
                var scale = NativeMethods.GetDpiForMonitor(handle, 0, out var dpi, out _) == 0 ? dpi / 96d : 1;
                monitors.Add(new(info.Device, Convert(info.Monitor), Convert(info.Work), scale, (info.Flags & 1) != 0));
            }

            return true;
        }, 0);
        return monitors;
    }

    private static PixelRect Convert(NativeMethods.Rect r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
}

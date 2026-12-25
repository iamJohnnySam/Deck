using System.Runtime.InteropServices;
using Deck.Core.Edge;
using Deck.Core.Settings;

namespace Deck.App.Platform;

/// <summary>Asks Windows which picture or plain colour a monitor's desktop shows.</summary>
internal static class DesktopPicture
{
    /// <summary>The picture's path, or null and the plain colour behind it.</summary>
    public static (string? Path, Rgb Colour) For(MonitorInfo monitor)
    {
        var desktop = (IDesktopWallpaper)new DesktopWallpaper();
        try
        {
            desktop.GetBackgroundColor(out var colour);
            var plain = new Rgb((byte)colour, (byte)(colour >> 8), (byte)(colour >> 16));
            desktop.GetMonitorDevicePathCount(out var count);
            for (var i = 0u; i < count; i++)
            {
                desktop.GetMonitorDevicePathAt(i, out var id);

                // Windows also lists monitors that are not connected now, and those have no place.
                if (desktop.GetMonitorRECT(id, out var r) != 0 || (r.Left, r.Top) != (monitor.Bounds.X, monitor.Bounds.Y))
                    continue;
                return desktop.GetWallpaper(id, out var path) == 0 && File.Exists(path) ? (path, plain) : (null, plain);
            }

            return (null, plain);
        }
        finally
        {
            Marshal.FinalReleaseComObject(desktop);
        }
    }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaper;

    // The methods up to the last one used, in the order Windows declares them.
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] string path);
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] out string path);
        void GetMonitorDevicePathAt(uint index, [MarshalAs(UnmanagedType.LPWStr)] out string monitor);
        void GetMonitorDevicePathCount(out uint count);
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out NativeMethods.Rect rect);
        void SetBackgroundColor(uint colour);
        void GetBackgroundColor(out uint colour);
    }
}

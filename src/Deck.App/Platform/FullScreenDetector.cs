using System.Text;
using Deck.Core.Edge;

namespace Deck.App.Platform;

/// <summary>Spots a window that covers a whole monitor, such as a video, game or presentation.</summary>
public sealed class FullScreenDetector : IFullScreenDetector
{
    private const uint RootAncestor = 2;
    private static readonly string[] ShellClasses = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow"];

    public bool IsFullScreen(MonitorInfo monitor)
    {
        var b = monitor.Bounds;
        var centre = new NativeMethods.Point { X = b.X + b.Width / 2, Y = b.Y + b.Height / 2 };
        return Covers(NativeMethods.GetForegroundWindow(), b)
            || Covers(NativeMethods.GetAncestor(NativeMethods.WindowFromPoint(centre), RootAncestor), b);
    }

    private static bool Covers(nint window, PixelRect monitor)
    {
        if (window == 0 || !NativeMethods.GetWindowRect(window, out var r)
            || r.Left > monitor.X || r.Top > monitor.Y || r.Right < monitor.Right || r.Bottom < monitor.Bottom)
            return false;

        // A maximised window also reaches the edges when the taskbar hides itself.
        if (NativeMethods.IsZoomed(window) && (NativeMethods.GetWindowLong(window, NativeMethods.GwlStyle) & NativeMethods.WsCaption) == NativeMethods.WsCaption)
            return false;

        _ = NativeMethods.GetWindowThreadProcessId(window, out var process);
        if (process == Environment.ProcessId)
            return false;

        var name = new StringBuilder(64);
        _ = NativeMethods.GetClassNameW(window, name, name.Capacity);
        return !ShellClasses.Contains(name.ToString());
    }
}

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Deck.App.Platform;

namespace Deck.App.Live;

/// <summary>Hears from Windows when something is copied.</summary>
public sealed class ClipboardWatch : IClipboardWatch, IDisposable
{
    private const int WmClipboardUpdate = 0x031D;
    private HwndSource? window;

    public event Action? Changed;

    public void Start()
    {
        if (window is not null)
            return;
        window = new(new HwndSourceParameters("Deck clipboard") { ParentWindow = NativeMethods.HwndMessage, WindowStyle = 0 });
        window.AddHook(OnMessage);
        AddClipboardFormatListener(window.Handle);
    }

    public void Stop()
    {
        if (window is null)
            return;
        RemoveClipboardFormatListener(window.Handle);
        window.Dispose();
        window = null;
    }

    public void Dispose() => Stop();

    public string? Read()
    {
        try
        {
            return Clipboard.GetDataObject() is { } data ? TextOf(data) : null;
        }
        catch (Exception problem) when (problem is COMException or OutOfMemoryException)
        {
            // Another program holds the clipboard, or took back what it had there.
            return null;
        }
    }

    public bool Write(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, true);
            return true;
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <summary>The text, unless its program marked it as private. Password managers do, in one of these ways that Windows documents.</summary>
    public static string? TextOf(IDataObject data)
    {
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) || data.GetDataPresent("Clipboard Viewer Ignore", false))
            return null;
        if (data.GetDataPresent("CanIncludeInClipboardHistory", false)
            && !(data.GetData("CanIncludeInClipboardHistory", false) is MemoryStream { Length: >= 4 } answer && BitConverter.ToInt32(answer.ToArray(), 0) != 0))
            return null;
        return data.GetDataPresent(DataFormats.UnicodeText, true) ? data.GetData(DataFormats.UnicodeText, true) as string : null;
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmClipboardUpdate)
            Changed?.Invoke();
        return 0;
    }

    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(nint window);
}

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Deck.App.Settings;

/// <summary>A normal window in Deck's colours, including its title bar.</summary>
public class DeckWindow : Window, IDeckWindow
{
    private const int DarkTitleBar = 20;

    public DeckWindow()
    {
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13.5;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Ink");
    }

    public void ShowInFront()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    public void MatchTitleBar(bool dark)
    {
        var value = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).EnsureHandle(), DarkTitleBar, ref value, sizeof(int));
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        (DataContext as IDisposable)?.Dispose();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}

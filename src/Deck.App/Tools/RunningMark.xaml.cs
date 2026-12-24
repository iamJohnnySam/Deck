using System.Windows;
using System.Windows.Interop;
using Deck.App.Platform;
using Deck.Core.Edge;

namespace Deck.App.Tools;

/// <summary>A small label in a corner of the main screen while a tool runs. The mouse goes straight through it.</summary>
public sealed partial class RunningMark : Window
{
    private readonly nint handle;
    private MonitorInfo? monitor;
    private Side side;

    public RunningMark()
    {
        InitializeComponent();
        handle = new WindowInteropHelper(this).EnsureHandle();
        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle,
            style | NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate | NativeMethods.WsExTransparent);
        SizeChanged += (_, _) => Place();
    }

    /// <summary>Goes in the bottom corner away from the toolbar. No text hides it.</summary>
    public void Say(string? text, MonitorInfo? monitor, Side toolbar)
    {
        (this.monitor, side) = (monitor, toolbar);
        if (text is null || monitor is null)
        {
            Hide();
            return;
        }

        Words.Text = text;
        Show();
        Place();
    }

    private void Place()
    {
        if (monitor is null || !NativeMethods.GetWindowRect(handle, out var r))
            return;
        var area = monitor.WorkArea;
        NativeMethods.SetWindowPos(handle, NativeMethods.HwndTopmost,
            side == Side.Left ? area.Right - (r.Right - r.Left) : area.X, area.Bottom - (r.Bottom - r.Top), 0, 0,
            NativeMethods.SwpNoActivate | NativeMethods.SwpNoSize);
    }
}

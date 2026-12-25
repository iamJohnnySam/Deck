using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Deck.App.Themes;

/// <summary>
/// Keeps what is in lists within reach of screen readers when Windows' control styles are replaced. New styles make new controls
/// for a list's items, but WPF goes on describing the old ones, which it reports as off the screen.
/// </summary>
public static class ListAccess
{
    /// <summary>Call after the styles changed. A hidden window makes its new controls when it is next shown, so it waits until then.</summary>
    public static void Refresh(Window window)
    {
        window.IsVisibleChanged -= OnShown;
        if (window.IsVisible)
            RefreshSoon(window);
        else
            window.IsVisibleChanged += OnShown;
    }

    private static void OnShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        var window = (Window)sender;
        window.IsVisibleChanged -= OnShown;
        RefreshSoon(window);
    }

    /// <summary>After the layout that makes the new controls.</summary>
    private static void RefreshSoon(Window window) => window.Dispatcher.BeginInvoke(() => Forget(window), DispatcherPriority.Loaded);

    private static void Forget(DependencyObject parent)
    {
        // There is only something to forget when a screen reader has asked about the list before.
        if (parent is ItemsControl list && UIElementAutomationPeer.FromElement(list) is { } known)
        {
            known.ResetChildrenCache();
            foreach (var item in known.GetChildren() ?? [])
                item.ResetChildrenCache();
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            Forget(VisualTreeHelper.GetChild(parent, i));
    }
}

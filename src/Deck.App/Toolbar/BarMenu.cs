using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Deck.Core.Edge;

namespace Deck.App.Toolbar;

/// <summary>A right-click menu on the bar.</summary>
public sealed class BarMenu : ContextMenu
{
    /// <summary>A menu takes its font from the button it belongs to, and there that is a font of icons with no letters.</summary>
    public BarMenu()
    {
        (FontFamily, FontSize) = (new FontFamily("Segoe UI Variable Text, Segoe UI"), 13.5);

        // WPF looks for a style by exact type, and the theme only has one for ordinary menus.
        SetResourceReference(StyleProperty, typeof(ContextMenu));
    }

    /// <summary>Opens the element's menu on the side facing the screen. WPF reads this from the element and not from the menu.</summary>
    public static void PlaceBeside(FrameworkElement element, Side side)
    {
        ContextMenuService.SetPlacementTarget(element, element);
        ContextMenuService.SetPlacement(element, side switch
        {
            Side.Left => PlacementMode.Right,
            Side.Right => PlacementMode.Left,
            Side.Top => PlacementMode.Bottom,
            _ => PlacementMode.Top,
        });
    }
}

using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Deck.App.Toolbar;
using Deck.Core.Edge;

namespace Deck.App.Tests;

public sealed class BarMenuTests
{
    [Fact]
    public void Text_is_not_drawn_in_the_icon_font_of_its_button() => OnWindowThread(() =>
    {
        var icons = new FontFamily("Segoe Fluent Icons");
        var menu = new BarMenu { Items = { new MenuItem { Header = "Open" } } };
        var button = new Button { FontFamily = icons, FontSize = 40, ContextMenu = menu };
        var window = new Window { Left = -6000, Top = -6000, Width = 200, Height = 200, ShowActivated = false, ShowInTaskbar = false, Content = button };
        window.Resources.MergedDictionaries.Add(new() { Source = new("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        window.Resources[typeof(ContextMenu)] = new Style(typeof(ContextMenu), (Style)window.FindResource(typeof(ContextMenu))) { Setters = { new Setter(FrameworkElement.TagProperty, "themed") } };
        window.Show();
        (menu.PlacementTarget, menu.IsOpen) = (button, true);
        Assert.Contains("Segoe UI", ((MenuItem)menu.Items[0]!).FontFamily.Source);
        Assert.InRange(((MenuItem)menu.Items[0]!).FontSize, 12, 16);
        Assert.Equal("themed", menu.Tag);
        menu.IsOpen = false;
        window.Close();
    });

    [Theory]
    [InlineData(Side.Right, PlacementMode.Left)]
    [InlineData(Side.Left, PlacementMode.Right)]
    [InlineData(Side.Top, PlacementMode.Bottom)]
    [InlineData(Side.Bottom, PlacementMode.Top)]
    public void Opens_beside_the_bar_where_WPF_looks_for_it(Side side, PlacementMode expected) => OnWindowThread(() =>
    {
        var button = new Button { ContextMenu = new BarMenu() };
        BarMenu.PlaceBeside(button, side);
        Assert.Equal(expected, ContextMenuService.GetPlacement(button));
        Assert.Same(button, ContextMenuService.GetPlacementTarget(button));
    });

    [Fact]
    public void Button_the_bar_has_just_replaced_has_no_item() => OnWindowThread(() =>
        Assert.Null(ToolbarWindow.ItemOf(new Button { DataContext = BindingOperations.DisconnectedSource })));

    private static void OnWindowThread(Action test)
    {
        ExceptionDispatchInfo? problem = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception e)
            {
                problem = ExceptionDispatchInfo.Capture(e);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        problem?.Throw();
    }
}

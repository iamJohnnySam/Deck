using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Deck.Modules.RemoteAccess;

/// <summary>The panel in the toolbar: whether this PC accepts connections, what it is doing, and connecting to another PC.</summary>
public sealed class RemotePanel : StackPanel
{
    public RemotePanel(RemoteAccess app)
    {
        Width = 300;
        var accept = new CheckBox { Content = "Accept connections", IsChecked = app.Settings.Get<bool>("accept"), Margin = new(0, 0, 0, 8) };
        accept.Click += (_, _) => app.Settings.TrySet("accept", JsonSerializer.SerializeToElement(accept.IsChecked == true), out _);
        var status = new TextBlock { Text = app.Status, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8) };
        status.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var connect = new Button { Content = "Connect...", HorizontalAlignment = HorizontalAlignment.Left, Padding = new(14, 6, 14, 6) };
        connect.SetResourceReference(StyleProperty, "AccentButtonStyle");
        connect.Click += (_, _) => app.OpenWindow();

        void Update(object? sender, PropertyChangedEventArgs e) => Dispatcher.InvokeAsync(() =>
        {
            status.Text = app.Status;
            accept.IsChecked = app.Settings.Get<bool>("accept");
        });

        app.PropertyChanged += Update;
        Unloaded += (_, _) => app.PropertyChanged -= Update;
        Loaded += (_, _) =>
        {
            app.PropertyChanged -= Update;
            app.PropertyChanged += Update;
        };

        foreach (var part in new UIElement[] { accept, status, connect })
            Children.Add(part);
    }
}

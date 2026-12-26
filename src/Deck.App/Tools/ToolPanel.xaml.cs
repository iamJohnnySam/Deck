using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Deck.App.Tools;

public sealed partial class ToolPanel : UserControl, IDisposable
{
    public ToolPanel(ToolPanelViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    public void Dispose() => ((ToolPanelViewModel)DataContext).Dispose();
}

/// <summary>Shows what it is bound to only when that is not null.</summary>
public sealed class ShowWhenSet : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

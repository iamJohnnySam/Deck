using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Deck.App.Toolbar;

/// <summary>Shows an element while a list has items.</summary>
public sealed class VisibleWhenAny : IValueConverter
{
    public static VisibleWhenAny Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

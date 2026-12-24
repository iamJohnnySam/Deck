using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Deck.Core.Notes;

namespace Deck.App.Notes;

public sealed partial class NotesPanel : UserControl, IDisposable
{
    public NotesPanel(NotesPanelViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    public void Dispose() => ((NotesPanelViewModel)DataContext).Dispose();
}

/// <summary>Shows a note colour's name as that colour.</summary>
public sealed class PaperBrush : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var colour = NoteColours.Find((string)value).Bar;
        return new SolidColorBrush(Color.FromRgb(colour.R, colour.G, colour.B));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

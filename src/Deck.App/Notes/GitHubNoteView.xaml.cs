using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Deck.App.Notes;

/// <summary>The body of a GitHub note.</summary>
public sealed partial class GitHubNoteView : UserControl
{
    public GitHubNoteView() => InitializeComponent();

    public event RoutedEventHandler? SignInAsked;

    private GitHubNoteViewModel? Model => DataContext as GitHubNoteViewModel;

    public void TakeFocus()
    {
        if (Model is { IsChoosing: true })
            Repository.Focus();
        else
            MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private void OnSignIn(object sender, RoutedEventArgs e) => SignInAsked?.Invoke(this, e);

    private void OnRepositoryKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        Model?.ShowIssuesCommand.Execute(null);
        e.Handled = true;
    }

    private void OnWrite(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => DraftTitle.Focus());

    private void OnFormKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control)
            return;
        Model?.SendCommand.Execute(null);
        e.Handled = true;
    }
}

/// <summary>GitHub gives a label's colour as six hex digits.</summary>
public sealed class LabelBrush : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        int.TryParse(value as string, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb))
            : Brushes.Transparent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

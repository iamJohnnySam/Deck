using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Deck.App.Settings;

public sealed partial class SettingsWindow : DeckWindow
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        VersionText.Text = $"Deck {typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3)}";
        ShowPage();
    }

    private void OnPageChosen(object sender, SelectionChangedEventArgs e) => ShowPage();

    private void ShowPage()
    {
        if (Pages is null)
            return;
        for (var i = 0; i < Pages.Children.Count; i++)
            Pages.Children[i].Visibility = i == Navigation.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        Scroller.ScrollToTop();
    }

    private void OnBrowseSaveFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose where Deck saves your files" };
        if (dialog.ShowDialog(this) == true)
            ((SettingsViewModel)DataContext).SaveFolder = dialog.FolderName;
    }
}

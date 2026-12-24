using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Deck.App.Settings;

public sealed partial class SettingsWindow : DeckWindow
{
    private const string Guide = "https://github.com/iamJohnnySam/Deck/blob/main/docs/BUILD_AN_APP.md";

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

    private void OnAddZip(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose an app's zip file", Filter = "Zip files|*.zip" };
        if (dialog.ShowDialog(this) == true)
            ((SettingsViewModel)DataContext).AddApp(dialog.FileName);
    }

    private void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose the folder that holds deck.json" };
        if (dialog.ShowDialog(this) == true)
            ((SettingsViewModel)DataContext).AddApp(dialog.FolderName);
    }

    private void OnShowGuide(object sender, RoutedEventArgs e)
    {
        using var browser = Process.Start(new ProcessStartInfo(Guide) { UseShellExecute = true });
    }

    private void OnBrowseSaveFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose where Deck saves your files" };
        if (dialog.ShowDialog(this) == true)
            ((SettingsViewModel)DataContext).SaveFolder = dialog.FolderName;
    }
}

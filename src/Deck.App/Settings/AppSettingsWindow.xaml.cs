namespace Deck.App.Settings;

public sealed partial class AppSettingsWindow : DeckWindow
{
    public AppSettingsWindow(AppSettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}

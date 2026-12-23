namespace Deck.App.Settings;

public sealed partial class PinSettingsWindow : DeckWindow
{
    public PinSettingsWindow(PinSettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}

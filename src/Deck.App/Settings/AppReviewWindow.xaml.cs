namespace Deck.App.Settings;

public sealed partial class AppReviewWindow : DeckWindow
{
    public AppReviewWindow(AppReviewViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.Done += Close;
    }
}

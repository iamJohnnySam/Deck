using System.Windows;
using Deck.App.Settings;

namespace Deck.App.Notes;

public sealed partial class GitHubSignInWindow : DeckWindow
{
    public GitHubSignInWindow(GitHubSignInViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        if (!viewModel.IsDone)
            _ = viewModel.StartAsync();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

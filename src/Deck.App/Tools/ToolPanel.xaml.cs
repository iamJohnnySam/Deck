using System.Windows.Controls;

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

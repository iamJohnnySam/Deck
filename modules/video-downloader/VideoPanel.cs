using System.Windows;
using System.Windows.Markup;

namespace Deck.Modules.VideoDownloader;

/// <summary>The panel in the toolbar. Its look is in VideoPanel.xaml.</summary>
public static class VideoPanel
{
    public static FrameworkElement Create(VideoDownloader app)
    {
        using var xaml = typeof(VideoPanel).Assembly.GetManifestResourceStream("VideoPanel.xaml")!;
        var panel = (FrameworkElement)XamlReader.Load(xaml);
        panel.DataContext = app;
        panel.Loaded += (_, _) => app.Look();
        return panel;
    }
}

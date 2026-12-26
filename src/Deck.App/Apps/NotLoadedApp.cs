using System.Windows;
using System.Windows.Controls;
using Deck.Core.Apps;

namespace Deck.App.Apps;

/// <summary>Stands in for an installed app that could not be loaded. Its panel says why.</summary>
public sealed class NotLoadedApp(InstalledApp app, string problem) : IDeckApp
{
    public AppDescriptor Descriptor { get; } = app.Manifest.Describe(app.Folder) with { Actions = [] };
    public string Problem => problem;

    public object CreatePanel(AppSettings settings) =>
        new TextBlock { Text = problem, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16) };

    public void Invoke(string actionId) { }
}

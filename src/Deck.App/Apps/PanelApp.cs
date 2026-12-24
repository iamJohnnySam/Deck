using System.Windows;
using System.Windows.Media;
using Deck.App.Platform;
using Deck.App.Themes;
using Deck.Core.Apps;
using Deck.Core.Pins;
using Deck.Core.Storage;

namespace Deck.App.Apps;

/// <summary>What panel apps need from the rest of Deck.</summary>
public sealed record PanelServices(PanelBrowser Browser, JsonFileStore Data, ThemeService Theme, IItemLauncher Launcher, Action<string, string> Notify, TimeProvider Clock, Log Log);

/// <summary>An added app whose page opens in the toolbar's panel.</summary>
public sealed class PanelApp(InstalledApp app, PanelServices deck) : IDeckApp, IPanelHost
{
    private PanelView? view;

    public AppDescriptor Descriptor { get; } = app.Manifest.Describe(app.Folder);

    IReadOnlyDictionary<string, string> IPanelHost.Theme => new Dictionary<string, string>
    {
        ["mode"] = deck.Theme.IsDark ? "dark" : "light",
        ["background"] = Colour("Panel"),
        ["sunken"] = Colour("Sunken"),
        ["ink"] = Colour("Ink"),
        ["muted"] = Colour("Muted"),
        ["line"] = Colour("Line"),
        ["accent"] = Colour("Accent"),
        ["accentInk"] = Colour("AccentInk"),
        ["onAccent"] = Colour("TextOnAccentFillColorPrimaryBrush"),
    };

    public object CreatePanel(AppSettings settings) =>
        view = new PanelView(app, new PanelBridge(app.Manifest, settings, deck.Data, this, deck.Clock), settings, deck.Browser, deck.Theme, deck.Log);

    public void Invoke(string actionId) => view?.SendAction(actionId);

    void IPanelHost.Notify(string title, string text) => deck.Notify(title, text);

    string? IPanelHost.OpenLink(string address) => deck.Launcher.Open(new PinnedItem("", "The link", PinKind.Link, address));

    private static string Colour(string key) =>
        Application.Current.Resources[key] is SolidColorBrush { Color: var c } ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : "";
}

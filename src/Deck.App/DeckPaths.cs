namespace Deck.App;

/// <summary>Where Deck keeps its own files on this PC.</summary>
public sealed record DeckPaths(string Root)
{
    public static DeckPaths Default { get; } =
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Deck"));

    public string Data => Path.Combine(Root, "data");
    public string AppsLocal => Path.Combine(Root, "apps-local");

    /// <summary>The settings files that window apps read.</summary>
    public string AppsLive => Path.Combine(Root, "apps-live");

    public string Logs => Path.Combine(Root, "logs");
    public string Baseline => Path.Combine(Root, "sync-baseline.json");
}

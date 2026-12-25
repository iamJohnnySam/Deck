namespace Deck.Core.Settings;

public enum StripPattern { None, Web, Dots, Stripes, Waves, Weave }

/// <summary>A named look: the bar's gradient and pattern, plus the accent that suits it.</summary>
public sealed record ColourTheme(string Id, string Name, string Accent, IReadOnlyList<string> Stops, StripPattern Pattern = StripPattern.None)
{
    public const string DefaultId = "ocean";

    /// <summary>The theme that takes its colours from the desktop picture. The listed colours stand in until that has been read.</summary>
    public const string WallpaperId = "wallpaper";

    public static IReadOnlyList<ColourTheme> All { get; } =
    [
        new("ocean", "Ocean", "#1583B5", ["#0A3D66", "#0C6491", "#0B7478"]),
        new("sunset", "Sunset", "#D2512A", ["#5B1A55", "#A92B4C", "#B8481B"]),
        new("aurora", "Aurora", "#168A6B", ["#0B6B55", "#1D5F8F", "#6A3AA6"]),
        new("candy", "Candy", "#CC3C8E", ["#B52A7C", "#8438B8", "#3B51C4"]),
        new("grape", "Grape", "#7A4FD0", ["#2E1A66", "#5B31A3", "#8A35A0"]),
        new("web", "Web", "#D4202E", ["#D3182A", "#C41A35", "#1C49B8", "#123A9E"], StripPattern.Web),
        new("moss", "Moss", "#3F8248", ["#23492F", "#2F5D3A"], StripPattern.Dots),
        new("denim", "Denim", "#3E6FA8", ["#22395C", "#2C4A75"], StripPattern.Stripes),
        new("terracotta", "Terracotta", "#B9573A", ["#7A3424", "#8E4029"], StripPattern.Waves),
        new("carbon", "Carbon", "#4F7CAC", ["#1B1C1F", "#26282C"], StripPattern.Weave),
        new("graphite", "Graphite", "#55708C", ["#232427", "#232427"]),
        new(WallpaperId, "Wallpaper", "#55708C", ["#232A33", "#2C3540"]),
    ];

    public static ColourTheme Find(string? id) => All.FirstOrDefault(t => t.Id == id) ?? All.First(t => t.Id == DefaultId);

    public static string PatternColour(StripPattern pattern) => pattern == StripPattern.Web ? "#C8CBD0" : "#FFFFFF";

    /// <summary>How much of the blurred desktop a theme covers.</summary>
    public static double TintStrength(StripPattern pattern) => pattern == StripPattern.None ? 0.62 : 0.8;

    /// <summary>How strongly a pattern is drawn over the bar.</summary>
    public static double PatternStrength(StripPattern pattern) => pattern switch
    {
        StripPattern.None => 0,
        StripPattern.Web => 0.9,
        _ => 0.10,
    };
}

/// <summary>Window colours lightly tinted by a theme, and the bar's own colours.</summary>
public sealed record ThemeColours(Rgb Bg, Rgb Panel, Rgb Sunken, Rgb Ink, Rgb Muted, Rgb Line, Rgb Danger, Rgb StripAccent, Rgb StripOverlay,
    double RestStrength, double HoverStrength, double ActiveStrength)
{
    private static readonly Rgb White = new(255, 255, 255);
    private static readonly Rgb Black = new(0, 0, 0);

    public static ThemeColours Derive(ColourTheme theme, bool dark)
    {
        var tint = Rgb.Parse(theme.Accent);
        Rgb Neutral(string light, string deep, double amount) => Rgb.Parse(dark ? deep : light).Mix(tint, amount);

        var sunken = Neutral("#F0F0EE", "#17181A", 0.07);
        var ink = Neutral("#1C1D20", "#EDEDEB", 0.05);
        var stops = theme.Stops.Select(Rgb.Parse).ToArray();

        // Bright bars darken under the pointer and dark bars lighten, so white icons stay clear on both.
        var bright = stops.Any(s => AccentPalette.Contrast(White, s) < 11);
        // Light threads would hide white icons, so the web gets a dark backing behind each one.
        var backed = theme.Pattern == StripPattern.Web;
        return new(
            Neutral("#F6F6F4", "#141517", 0.06),
            Neutral("#FFFFFF", "#1C1D20", 0.03),
            sunken,
            ink,
            Neutral("#5A5E66", "#A6A9B0", 0.05),
            Neutral("#DDDCD6", "#303136", 0.14),
            Rgb.Parse(dark ? "#F59A92" : "#A81D13"),
            Lighten(tint, stops),
            bright ? Black : White,
            backed ? 0.5 : 0,
            backed ? 0.62 : 0.14,
            backed ? 0.74 : 0.26);
    }

    private static Rgb Lighten(Rgb colour, Rgb[] stops)
    {
        for (var amount = 0.0; amount < 1; amount += 0.05)
        {
            var candidate = colour.Mix(White, amount);
            if (stops.All(s => AccentPalette.Contrast(candidate, s) >= 5.5))
                return candidate;
        }

        return White;
    }
}

namespace Deck.Core.Settings;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Parse(string hex) => new(
        Convert.ToByte(hex.Substring(1, 2), 16), Convert.ToByte(hex.Substring(3, 2), 16), Convert.ToByte(hex.Substring(5, 2), 16));

    public Rgb Mix(Rgb other, double amount) => new(Blend(R, other.R, amount), Blend(G, other.G, amount), Blend(B, other.B, amount));

    private static byte Blend(byte from, byte to, double amount) => (byte)Math.Round(from + (to - from) * amount);
}

/// <summary>The family of colours made from one accent, adjusted until each is readable on its background.</summary>
public sealed record AccentPalette(Rgb Accent, Rgb Hover, Rgb Ink, Rgb Soft, Rgb Line, Rgb OnAccent)
{
    public const string LightPanel = "#FFFFFF";
    public const string DarkPanel = "#1E1F22";

    private static readonly Rgb White = new(255, 255, 255);
    private static readonly Rgb Black = new(0, 0, 0);

    public static AccentPalette Derive(string accent, bool dark) => Derive(accent, dark, Rgb.Parse(dark ? DarkPanel : LightPanel));

    public static AccentPalette Derive(string accent, bool dark, Rgb panel)
    {
        var brand = Rgb.Parse(accent);
        var away = dark ? White : Black;

        var fill = MixUntil(brand, away, start: dark ? 0.15 : 0, panel, minimum: 3);
        var ink = MixUntil(fill, away, start: dark ? 0.25 : 0.38, panel, minimum: 4.5);
        Rgb[] textChoices = [White, fill.Mix(Black, 0.88), Black];

        return new(
            fill,
            fill.Mix(away, dark ? 0.15 : 0.12),
            ink,
            panel.Mix(fill, dark ? 0.16 : 0.12),
            panel.Mix(fill, dark ? 0.38 : 0.40),
            textChoices.Cast<Rgb?>().FirstOrDefault(c => Contrast(c!.Value, fill) >= 4.5) ?? Black);
    }

    /// <summary>The WCAG contrast ratio, from 1 to 21.</summary>
    public static double Contrast(Rgb a, Rgb b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static Rgb MixUntil(Rgb from, Rgb to, double start, Rgb background, double minimum)
    {
        var amount = start;
        while (amount < 1 && Contrast(from.Mix(to, amount), background) < minimum)
            amount = Math.Min(1, amount + 0.05);
        return from.Mix(to, amount);
    }

    private static double Luminance(Rgb c)
    {
        static double Channel(byte value)
        {
            var v = value / 255d;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }
}

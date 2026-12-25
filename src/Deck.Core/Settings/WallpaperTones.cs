namespace Deck.Core.Settings;

/// <summary>Turns a small copy of the desktop picture into frosted glass and a theme. Pixels are blue, green, red, alpha.</summary>
public static class WallpaperTones
{
    /// <summary>More than white icons need by themselves, because an icon under the pointer sits on a lighter patch.</summary>
    private const double IconContrast = 8;
    private const int HueSteps = 24;
    private static readonly Rgb White = new(255, 255, 255);
    private static readonly Rgb Black = new(0, 0, 0);

    /// <summary>Repeated averaging along rows and then columns, which comes close to a true soft blur.</summary>
    public static byte[] Blur(byte[] pixels, int width, int height, int radius, int passes)
    {
        var (from, to) = ((byte[])pixels.Clone(), new byte[pixels.Length]);
        for (var pass = 0; pass < passes; pass++)
        {
            for (var y = 0; y < height; y++)
                Average(from, to, y * width * 4, 4, width, radius);
            for (var x = 0; x < width; x++)
                Average(to, from, x * 4, width * 4, height, radius);
        }

        return from;
    }

    /// <summary>Darkens only what would hide white icons.</summary>
    public static byte[] Darken(byte[] pixels)
    {
        var result = (byte[])pixels.Clone();
        for (var i = 0; i < result.Length; i += 4)
        {
            var colour = Readable(new(result[i + 2], result[i + 1], result[i]), IconContrast);
            (result[i + 2], result[i + 1], result[i], result[i + 3]) = (colour.R, colour.G, colour.B, 255);
        }

        return result;
    }

    /// <summary>A theme built around the picture's strongest colour.</summary>
    public static ColourTheme Theme(byte[] pixels)
    {
        var weights = new double[HueSteps];
        var total = 0.0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var (hue, strength) = HueOf(new(pixels[i + 2], pixels[i + 1], pixels[i]));
            weights[(int)(hue * HueSteps) % HueSteps] += strength * strength;
            total++;
        }

        var best = Array.IndexOf(weights, weights.Max());
        var saturation = weights[best] / Math.Max(1, total) < 0.004 ? 0.10 : 0.55;
        var main = (best + 0.5) / HueSteps;

        // The second colour is the stronger neighbour, so the bar shades towards what is in the picture.
        var towards = weights[(best + 2) % HueSteps] >= weights[(best + HueSteps - 2) % HueSteps] ? 1.0 : -1.0;
        var second = main + towards * 1.6 / HueSteps;
        return new(ColourTheme.WallpaperId, "Wallpaper", Hex(Colour(main, saturation, 0.46)),
            [Hex(Readable(Colour(main, saturation, 0.20), 7)), Hex(Readable(Colour(second, saturation, 0.29), 7))]);
    }

    private static void Average(byte[] from, byte[] to, int start, int step, int count, int radius)
    {
        radius = Math.Min(radius, count - 1);
        for (var channel = 0; channel < 4; channel++)
        {
            int At(int i) => from[start + Math.Clamp(i, 0, count - 1) * step + channel];
            var sum = 0;
            for (var i = -radius; i <= radius; i++)
                sum += At(i);
            for (var i = 0; i < count; i++)
            {
                to[start + i * step + channel] = (byte)((sum + radius) / (radius * 2 + 1));
                sum += At(i + radius + 1) - At(i - radius);
            }
        }
    }

    private static Rgb Readable(Rgb colour, double contrast)
    {
        var amount = 0.0;
        while (AccentPalette.Contrast(White, colour.Mix(Black, amount)) < contrast)
            amount += 0.02;
        return colour.Mix(Black, amount);
    }

    /// <summary>Hue from 0 to 1, and how much colour there is.</summary>
    private static (double Hue, double Strength) HueOf(Rgb c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B)), range = max - min;
        if (range == 0)
            return (0, 0);
        var sixth = max == c.R ? (c.G - c.B) / range : max == c.G ? 2 + (c.B - c.R) / range : 4 + (c.R - c.G) / range;
        return ((sixth + 6) % 6 / 6, range / 255);
    }

    private static Rgb Colour(double hue, double saturation, double lightness)
    {
        var reach = saturation * Math.Min(lightness, 1 - lightness);
        byte Channel(double n)
        {
            var k = (n + (hue + 1) % 1 * 12) % 12;
            return (byte)Math.Round(255 * (lightness - reach * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1))));
        }

        return new(Channel(0), Channel(8), Channel(4));
    }

    private static string Hex(Rgb c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}

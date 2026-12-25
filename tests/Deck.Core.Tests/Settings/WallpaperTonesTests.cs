using Deck.Core.Settings;

namespace Deck.Core.Tests.Settings;

public class WallpaperTonesTests
{
    private static readonly Rgb White = new(255, 255, 255);

    private static byte[] Picture(params (Rgb Colour, int Count)[] parts) =>
        [.. parts.SelectMany(p => Enumerable.Repeat(p.Colour, p.Count)).SelectMany(c => new byte[] { c.B, c.G, c.R, 255 })];

    [Fact]
    public void Blur_evens_out_a_sharp_edge_and_keeps_a_flat_picture()
    {
        var edge = Picture((new(0, 0, 0), 8), (new(240, 240, 240), 8));
        var soft = WallpaperTones.Blur(edge, 16, 1, 2, 2);
        Assert.InRange(soft[7 * 4], 40, 200);
        Assert.True(soft[0] < soft[7 * 4] && soft[7 * 4] < soft[15 * 4]);

        var flat = Picture((new(12, 90, 200), 64));
        Assert.Equal(flat, WallpaperTones.Blur(flat, 8, 8, 3, 2));
    }

    [Fact]
    public void Blur_copes_with_a_radius_larger_than_the_picture() =>
        Assert.Equal(16, WallpaperTones.Blur(Picture((new(1, 2, 3), 4)), 2, 2, 50, 2).Length);

    [Fact]
    public void Bright_pictures_are_darkened_until_white_icons_are_clear()
    {
        foreach (var colour in new Rgb[] { White, new(255, 230, 0), new(0, 255, 255), new(180, 180, 180) })
        {
            var pixels = WallpaperTones.Darken(Picture((colour, 1)));
            Assert.True(AccentPalette.Contrast(White, new(pixels[2], pixels[1], pixels[0])) >= 4.5);
            Assert.Equal(255, pixels[3]);
        }

        var dark = Picture((new(20, 30, 40), 1));
        Assert.Equal(dark, WallpaperTones.Darken(dark));
    }

    [Fact]
    public void Theme_takes_the_strongest_colour_not_the_commonest_grey()
    {
        var accent = Rgb.Parse(WallpaperTones.Theme(Picture((new(128, 128, 128), 80), (new(210, 40, 30), 20))).Accent);
        Assert.True(accent.R > accent.G + 60 && accent.R > accent.B + 60);
    }

    [Fact]
    public void Same_picture_gives_an_equal_theme()
    {
        var picture = Picture((new(20, 140, 90), 30), (new(60, 60, 190), 10));
        var (a, b) = (WallpaperTones.Theme(picture), WallpaperTones.Theme(picture));
        Assert.Equal((a.Accent, string.Join(",", a.Stops)), (b.Accent, string.Join(",", b.Stops)));
    }

    [Fact]
    public void Icons_stay_readable_on_the_glass_of_every_theme_over_the_brightest_pictures()
    {
        foreach (var bright in new Rgb[] { White, new(255, 255, 0), new(0, 255, 255), new(255, 170, 200) })
        {
            var pixels = WallpaperTones.Darken(Picture((bright, 1)));
            var frost = new Rgb(pixels[2], pixels[1], pixels[0]);
            foreach (var theme in ColourTheme.All)
            {
                var c = ThemeColours.Derive(theme, true);
                foreach (var stop in theme.Stops.Select(Rgb.Parse))
                {
                    var glass = frost.Mix(stop, ColourTheme.TintStrength(theme.Pattern));
                    Assert.True(AccentPalette.Contrast(c.StripAccent, glass) >= 3, $"marker on {theme.Id}: {AccentPalette.Contrast(c.StripAccent, glass)}");
                    foreach (var overlay in new[] { c.RestStrength, c.HoverStrength, c.ActiveStrength })
                        Assert.True(AccentPalette.Contrast(White, glass.Mix(c.StripOverlay, overlay)) >= 4.5, $"{theme.Id} at {overlay}: {AccentPalette.Contrast(White, glass.Mix(c.StripOverlay, overlay))}");
                }
            }
        }
    }

    public static IEnumerable<TheoryDataRow<int, int, int>> Colours() =>
        [new(255, 255, 255), new(0, 0, 0), new(128, 128, 128), new(255, 255, 0), new(0, 255, 255), new(255, 0, 0), new(0, 0, 255), new(250, 200, 170)];

    [Theory]
    [MemberData(nameof(Colours))]
    public void Every_wallpaper_gives_a_readable_theme(int r, int g, int b)
    {
        var theme = WallpaperTones.Theme(Picture((new((byte)r, (byte)g, (byte)b), 16)));
        Assert.Equal(ColourTheme.WallpaperId, theme.Id);
        foreach (var dark in new[] { false, true })
        {
            var c = ThemeColours.Derive(theme, dark);
            foreach (var stop in theme.Stops.Select(Rgb.Parse))
            {
                Assert.True(AccentPalette.Contrast(c.StripAccent, stop) >= 3);
                foreach (var overlay in new[] { c.RestStrength, c.HoverStrength, c.ActiveStrength })
                    Assert.True(AccentPalette.Contrast(White, stop.Mix(c.StripOverlay, overlay)) >= 4.5);
            }

            foreach (var background in new[] { c.Bg, c.Panel, c.Sunken })
                Assert.True(AccentPalette.Contrast(c.Ink, background) >= 7 && AccentPalette.Contrast(c.Muted, background) >= 4.5);
        }
    }
}

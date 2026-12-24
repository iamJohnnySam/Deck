using Deck.Core.Edge;
using Deck.Core.Settings;

namespace Deck.Core.Tests.Settings;

public class ColourThemeTests
{
    private static readonly Rgb White = new(255, 255, 255);

    public static IEnumerable<TheoryDataRow<string, bool>> Cases() =>
        from theme in ColourTheme.All from dark in new[] { false, true } select new TheoryDataRow<string, bool>(theme.Id, dark);

    [Fact]
    public void New_installs_open_from_the_right_after_400_ms()
    {
        var settings = new MachineSettings();
        Assert.Equal((Side.Right, 400), (settings.Side, settings.DwellMs));
    }

    [Fact]
    public void There_are_gradient_patterned_and_web_themes_with_unique_ids()
    {
        Assert.Equal(ColourTheme.All.Count, ColourTheme.All.Select(t => t.Id).Distinct().Count());
        Assert.True(ColourTheme.All.Count(t => t.Pattern == StripPattern.None && t.Stops.Distinct().Count() > 1) >= 4);
        Assert.True(ColourTheme.All.Count(t => t.Pattern is not (StripPattern.None or StripPattern.Web)) >= 4);
        Assert.Equal(StripPattern.Web, ColourTheme.Find("web").Pattern);
    }

    [Theory]
    [InlineData("no-such-theme")]
    [InlineData(null)]
    public void Unknown_theme_falls_back_to_the_default(string? id)
    {
        Assert.Equal(ColourTheme.DefaultId, new AppearanceSettings { ColourTheme = id! }.ColourTheme);
        Assert.Equal(ColourTheme.DefaultId, ColourTheme.Find(id).Id);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Text_is_readable_on_windows_and_panels(string id, bool dark)
    {
        var c = ThemeColours.Derive(ColourTheme.Find(id), dark);
        foreach (var background in new[] { c.Bg, c.Panel, c.Sunken })
        {
            Assert.True(AccentPalette.Contrast(c.Ink, background) >= 7, "main text");
            Assert.True(AccentPalette.Contrast(c.Muted, background) >= 4.5, "quiet text");
            Assert.True(AccentPalette.Contrast(c.Danger, background) >= 4.5, "errors");
            var accent = AccentPalette.Derive(ColourTheme.Find(id).Accent, dark, background);
            Assert.True(AccentPalette.Contrast(accent.Ink, background) >= 4.5, "accent text");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Bar_text_stays_readable_over_every_colour_pattern_and_state(string id, bool dark)
    {
        var theme = ColourTheme.Find(id);
        var c = ThemeColours.Derive(theme, dark);
        foreach (var stop in theme.Stops.Select(Rgb.Parse))
        {
            Assert.True(AccentPalette.Contrast(c.StripAccent, stop) >= 3, "marker on bar");
            foreach (var overlay in new[] { c.RestStrength, c.HoverStrength, c.ActiveStrength })
            {
                Assert.True(AccentPalette.Contrast(White, stop.Mix(c.StripOverlay, overlay)) >= 4.5, $"text on bar at {overlay}");
                var marked = stop.Mix(Rgb.Parse(ColourTheme.PatternColour(theme.Pattern)), ColourTheme.PatternStrength(theme.Pattern));
                Assert.True(AccentPalette.Contrast(White, marked.Mix(c.StripOverlay, overlay)) >= 4, $"over the pattern at {overlay}");
            }
        }
    }
}

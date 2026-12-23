using Deck.Core.Settings;

namespace Deck.Core.Tests.Settings;

public class AccentPaletteTests
{
    public static readonly TheoryData<string, bool> Cases = new(
        from accent in new[] { "#4F7CAC", "#0F8A7E", "#7A5FC8", "#C0436E", "#2B8A55", "#55595F", "#FFFF00", "#000000", "#FFFFFF" }
        from dark in new[] { false, true }
        select (accent, dark));

    [Fact]
    public void Contrast_of_black_and_white_is_21() =>
        Assert.Equal(21, AccentPalette.Contrast(Rgb.Parse("#000000"), Rgb.Parse("#FFFFFF")), 3);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_accent_stays_readable(string accent, bool dark)
    {
        var panel = Rgb.Parse(dark ? AccentPalette.DarkPanel : AccentPalette.LightPanel);
        var palette = AccentPalette.Derive(accent, dark);
        Assert.True(AccentPalette.Contrast(palette.Ink, panel) >= 4.5, "accent text on panel");
        Assert.True(AccentPalette.Contrast(palette.OnAccent, palette.Accent) >= 4.5, "text on accent");
        Assert.True(AccentPalette.Contrast(palette.Accent, panel) >= 3, "accent on panel");
    }
}

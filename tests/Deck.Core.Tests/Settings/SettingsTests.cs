using Deck.Core.Settings;
using Deck.Core.Storage;

namespace Deck.Core.Tests.Settings;

public sealed class SettingsTests : IDisposable
{
    private readonly TempFolder folder = new();
    public void Dispose() => folder.Dispose();

    private T Load<T>(string json) where T : new()
    {
        folder.Write("s.json", json);
        return new JsonFileStore(folder.Path, new ManualClock()).Load<T>("s.json").Value;
    }

    [Fact]
    public void Out_of_range_values_are_clamped()
    {
        var low = Load<MachineSettings>("""{ "dwellMs": 1, "closeDelayMs": 1, "zoneStart": -1, "zoneEnd": 9 }""");
        Assert.Equal((50, 100, 0d, 1d), (low.DwellMs, low.CloseDelayMs, low.ZoneStart, low.ZoneEnd));
        var high = Load<MachineSettings>("""{ "dwellMs": 99999, "closeDelayMs": 99999 }""");
        Assert.Equal((2000, 5000), (high.DwellMs, high.CloseDelayMs));

        var small = Load<AppearanceSettings>("""{ "opacity": 0, "iconSize": 1 }""");
        Assert.Equal((0.5, 16), (small.Opacity, small.IconSize));
        var large = Load<AppearanceSettings>("""{ "opacity": 7, "iconSize": 500 }""");
        Assert.Equal((1d, 48), (large.Opacity, large.IconSize));
    }

    [Fact]
    public void Null_values_fall_back_to_usable_ones()
    {
        var value = Load<MachineSettings>("""{ "pins": null, "apps": null, "disabledMonitors": null, "toggleShortcut": null, "saveFolder": null }""");
        Assert.Empty(value.Pins);
        Assert.Empty(value.Apps);
        Assert.Empty(value.DisabledMonitors);
        Assert.Equal("Ctrl+Alt+D", value.ToggleShortcut);
        Assert.Equal(new MachineSettings().SaveFolder, value.SaveFolder);
    }

    [Theory]
    [InlineData("#12abEF", "#12abEF")]
    [InlineData("red; drop", AppearanceSettings.DefaultAccent)]
    public void Accent_must_be_a_hex_colour(string input, string expected) =>
        Assert.Equal(expected, Load<AppearanceSettings>($$"""{ "accent": "{{input}}" }""").Accent);

    [Fact]
    public void Default_save_folder_is_Deck_in_Documents() =>
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Deck"), new MachineSettings().SaveFolder);

    [Theory]
    [InlineData("ctrl+alt+d", "Ctrl+Alt+D", 0x44)]
    [InlineData(" Shift + Ctrl + f12 ", "Ctrl+Shift+F12", 0x7B)]
    [InlineData("win+space", "Win+Space", 0x20)]
    [InlineData("Alt+7", "Alt+7", 0x37)]
    public void Shortcut_parses(string text, string expected, int virtualKey)
    {
        Assert.True(Shortcut.TryParse(text, out var shortcut));
        Assert.Equal(expected, shortcut.ToString());
        Assert.Equal(virtualKey, shortcut.VirtualKey);
    }

    [Theory]
    [InlineData("D")]
    [InlineData("Ctrl+")]
    [InlineData("Shift+D")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+D+E")]
    [InlineData("Ctrl+Banana")]
    [InlineData("")]
    [InlineData(null)]
    public void Unusable_shortcuts_are_rejected(string? text) => Assert.False(Shortcut.TryParse(text, out _));
}

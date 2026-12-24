using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Deck.Core.Settings;

public enum ThemeChoice { System, Light, Dark }

/// <summary>Looks that follow the user to other PCs.</summary>
public sealed partial record AppearanceSettings
{
    public const string DefaultAccent = "#1583B5";

    public ThemeChoice Theme { get; init; } = ThemeChoice.System;
    public string ColourTheme { get; init => field = Settings.ColourTheme.Find(value).Id; } = Settings.ColourTheme.DefaultId;
    public string Accent { get; init => field = value is not null && HexColour().IsMatch(value) ? value : DefaultAccent; } = DefaultAccent;
    public double Opacity { get; init => field = Math.Clamp(value, 0.5, 1); } = 1;
    public int IconSize { get; init => field = Math.Clamp(value, 16, 48); } = 24;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }

    [GeneratedRegex(@"\A#[0-9A-Fa-f]{6}\z")]
    public static partial Regex HexColour();
}

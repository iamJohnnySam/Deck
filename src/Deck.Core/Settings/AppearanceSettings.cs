using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Deck.Core.Motion;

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

    /// <summary>Shows a blurred copy of the desktop picture behind the theme's colours.</summary>
    public bool Glass { get; init; } = true;

    /// <summary>Slides the toolbar and its panel. Windows' own setting for animations also has to be on.</summary>
    public bool Animate { get; init; } = true;
    public MotionFeel Feel { get; init; } = MotionFeel.Springy;
    public MotionSpeed Speed { get; init; } = MotionSpeed.Normal;

    /// <summary>Shows what is going on in a small capsule on the main monitor.</summary>
    public bool Pill { get; init; } = true;
    public bool PillAtBottom { get; init; }
    public bool PillMusic { get; init; } = true;
    public bool PillVolume { get; init; } = true;

    /// <summary>Makes music shrink to a thin line until something about it changes.</summary>
    public bool PillTucks { get; init; } = true;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }

    [GeneratedRegex(@"\A#[0-9A-Fa-f]{6}\z")]
    public static partial Regex HexColour();
}

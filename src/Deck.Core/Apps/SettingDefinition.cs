using System.Globalization;
using System.Text.Json;
using Deck.Core.Settings;

namespace Deck.Core.Apps;

public enum SettingType { Text, Number, Toggle, Choice, Colour, File, Folder, Shortcut, Secret }

/// <summary>One setting an app declares. Deck builds the editor for it. Local settings stay on this PC.</summary>
public sealed record SettingDefinition(
    string Key,
    string Label,
    SettingType Type,
    JsonElement Default,
    double? Min = null,
    double? Max = null,
    IReadOnlyList<string>? Choices = null,
    bool Local = false)
{
    public static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);

    /// <summary>Returns a message for the user, or null when the value is acceptable.</summary>
    public string? Check(JsonElement value)
    {
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return Type switch
        {
            SettingType.Number => IsNumberInRange(value) ? null : NumberMessage(),
            SettingType.Toggle => value.ValueKind is JsonValueKind.True or JsonValueKind.False ? null : "Choose on or off.",
            SettingType.Choice => text is not null && Choices?.Contains(text) == true ? null : "Choose one of the listed options.",
            SettingType.Colour => text is not null && AppearanceSettings.HexColour().IsMatch(text) ? null : "Enter a colour such as #4F7CAC.",
            SettingType.Shortcut => text == "" || Shortcut.TryParse(text, out _) ? null : "Use Ctrl, Alt or Win with another key.",
            _ => text is not null ? null : "Enter text.",
        };
    }

    private bool IsNumberInRange(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
        && double.IsFinite(number) && !(number < Min) && !(number > Max);

    private string NumberMessage()
    {
        static string Show(double? n) => n!.Value.ToString(CultureInfo.CurrentCulture);
        return (Min, Max) switch
        {
            (not null, not null) => $"Enter a number from {Show(Min)} to {Show(Max)}.",
            (not null, null) => $"Enter a number of at least {Show(Min)}.",
            (null, not null) => $"Enter a number of at most {Show(Max)}.",
            _ => "Enter a number.",
        };
    }
}

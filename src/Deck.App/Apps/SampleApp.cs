using System.Windows.Controls;
using Deck.Core.Apps;

namespace Deck.App.Apps;

/// <summary>Exercises every kind of setting while Deck is developed. Loaded only with --sample-app.</summary>
public sealed class SampleApp : IDeckApp
{
    private readonly TextBlock text = new() { TextWrapping = System.Windows.TextWrapping.Wrap };
    private int count;

    public AppDescriptor Descriptor { get; } = new("sample", "Sample", AppKind.BuiltIn, "\uE80F",
        [new("count", "Count up")],
        [
            new("greeting", "Greeting", SettingType.Text, SettingDefinition.Json("Hello")),
            new("size", "Text size", SettingType.Number, SettingDefinition.Json(16), 8, 72),
            new("loud", "Capital letters", SettingType.Toggle, SettingDefinition.Json(false)),
            new("mood", "Mood", SettingType.Choice, SettingDefinition.Json("Calm"), Choices: ["Calm", "Busy"]),
            new("tint", "Tint", SettingType.Colour, SettingDefinition.Json("#4F7CAC")),
            new("keys", "Keys", SettingType.Shortcut, SettingDefinition.Json("")),
            new("file", "File", SettingType.File, SettingDefinition.Json(""), Local: true),
            new("folder", "Folder", SettingType.Folder, SettingDefinition.Json(""), Local: true),
            new("token", "Token", SettingType.Secret, SettingDefinition.Json(""), Local: true),
        ]);

    public object CreatePanel(AppSettings settings)
    {
        text.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        settings.Changed += _ => Show(settings);
        Show(settings);
        return text;
    }

    public void Invoke(string actionId)
    {
        count++;
        text.Text = $"Counted to {count}";
    }

    private void Show(AppSettings settings)
    {
        var greeting = settings.Get<string>("greeting");
        text.Text = settings.Get<bool>("loud") ? greeting.ToUpperInvariant() : greeting;
        text.FontSize = settings.Get<double>("size");
    }
}

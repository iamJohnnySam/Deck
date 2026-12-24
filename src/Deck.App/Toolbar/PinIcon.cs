using System.Windows;
using System.Windows.Controls;

namespace Deck.App.Toolbar;

/// <summary>Shows the icon Windows uses for a file, loaded away from the UI thread.</summary>
public sealed class PinIcon : Image
{
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(string), typeof(PinIcon), new PropertyMetadata(null, (d, _) => ((PinIcon)d).Load()));

    public string? Target
    {
        get => (string?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    private async void Load()
    {
        Source = null;
        if (Target is not { Length: > 0 } target)
            return;
        var icon = await ShellIcons.ReadAsync(target);
        if (Target == target)
            Source = icon;
    }
}

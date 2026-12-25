using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Deck.App.Toolbar;

/// <summary>Shows the icon Windows uses for a file, loaded away from the UI thread.</summary>
public sealed class PinIcon : Image
{
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(string), typeof(PinIcon), new PropertyMetadata(null, (d, _) => ((PinIcon)d).Load()));

    /// <summary>A picture file to show as it is, for an added app.</summary>
    public static readonly DependencyProperty PictureProperty = DependencyProperty.Register(
        nameof(Picture), typeof(string), typeof(PinIcon), new PropertyMetadata(null, (d, _) => ((PinIcon)d).LoadPicture()));

    public PinIcon()
    {
        // A synced folder may not be there yet when Deck starts with Windows, so look again each time the toolbar opens.
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && Source is null && Picture is null)
                Load();
        };
    }

    public string? Picture
    {
        get => (string?)GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    public string? Target
    {
        get => (string?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    private void LoadPicture()
    {
        Source = null;
        if (Picture is not { Length: > 0 } file)
            return;
        try
        {
            // Read whole and small, so the file stays free for updates and a huge picture costs little.
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.DecodePixelWidth = 96;
            picture.StreamSource = new MemoryStream(File.ReadAllBytes(file));
            picture.EndInit();
            picture.Freeze();
            Source = picture;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or OverflowException)
        {
            // An unreadable picture leaves the stand-in icon showing.
        }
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

using System.Windows.Media;
using System.Windows.Media.Imaging;
using Deck.App.Themes;
using Deck.Core.Settings;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class WallpaperTests : IDisposable
{
    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    private string Save(int width, int height, Func<int, int, Color> colour)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                (pixels[(y * width + x) * 4 + 2], pixels[(y * width + x) * 4 + 1], pixels[(y * width + x) * 4]) = (colour(x, y).R, colour(x, y).G, colour(x, y).B);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4)));
        var path = folder["picture.png"];
        using var file = File.Create(path);
        encoder.Save(file);
        return path;
    }

    [Fact]
    public void Picture_is_cut_to_the_screen_as_Windows_does()
    {
        // Red ends that a screen of this shape never shows.
        var path = Save(400, 100, (x, _) => x is < 100 or >= 300 ? Colors.Red : Colors.Blue);
        var look = Wallpaper.FromFile(path, 2);
        Assert.Equal(2, look.Frost.PixelWidth / (double)look.Frost.PixelHeight, 0.1);
        var accent = Rgb.Parse(look.Theme.Accent);
        Assert.True(accent.B > accent.R);
    }

    [Fact]
    public void Look_can_be_used_from_the_window_thread_and_leaves_the_picture_free()
    {
        var path = Save(64, 36, (_, _) => Colors.SeaGreen);
        Assert.True(Wallpaper.FromFile(path, 16 / 9d).Frost.IsFrozen);
        File.Delete(path);
    }

    [Fact]
    public void Tall_screens_and_tiny_pictures_work() =>
        Assert.True(Wallpaper.FromFile(Save(3, 2, (_, _) => Colors.White), 9 / 16d).Frost.PixelWidth >= 1);
}

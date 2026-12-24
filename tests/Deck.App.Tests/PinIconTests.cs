using System.Runtime.ExceptionServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Deck.App.Toolbar;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class PinIconTests : IDisposable
{
    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    private static void OnUiThread(Action action)
    {
        ExceptionDispatchInfo? problem = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                problem = ExceptionDispatchInfo.Capture(e);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        problem?.Throw();
    }

    [Fact]
    public void Own_picture_is_shown_and_its_file_stays_free() => OnUiThread(() =>
    {
        var file = folder["icon.png"];
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(256, 256, 96, 96, PixelFormats.Bgr32, null, new byte[256 * 256 * 4], 256 * 4)));
        using (var stream = File.Create(file))
            encoder.Save(stream);

        var icon = new PinIcon { Picture = file };
        Assert.Equal(96, ((BitmapSource)icon.Source).PixelWidth);
        File.Delete(file);
    });

    [Fact]
    public void Unreadable_picture_shows_nothing_and_does_no_harm() => OnUiThread(() =>
    {
        folder.Write("icon.png", "not a picture");
        Assert.Null(new PinIcon { Picture = folder["icon.png"] }.Source);
        Assert.Null(new PinIcon { Picture = folder["missing.png"] }.Source);
    });
}

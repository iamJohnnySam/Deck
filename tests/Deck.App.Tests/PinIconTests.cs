using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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

    /// <summary>A synced folder may not be there yet when Deck starts with Windows.</summary>
    [Fact]
    public void Icon_of_a_file_that_was_not_there_yet_is_read_when_the_toolbar_opens_again() => OnUiThread(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var icon = new PinIcon { Target = folder["late.txt"] };
        var window = new Window { Left = -6000, Top = -6000, Width = 100, Height = 100, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Content = icon };
        window.Show();
        Pump(() => false, 500);
        Assert.Null(icon.Source);

        folder.Write("late.txt", "here now");
        window.Hide();
        window.Show();
        Pump(() => icon.Source is not null, 5000);
        Assert.NotNull(icon.Source);
        window.Close();
    });

    private static void Pump(Func<bool> done, int milliseconds)
    {
        var end = Environment.TickCount64 + milliseconds;
        while (!done() && Environment.TickCount64 < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }
    }
}

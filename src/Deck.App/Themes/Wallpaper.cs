using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Deck.App.Platform;
using Deck.Core.Edge;
using Deck.Core.Settings;
using Microsoft.Win32;

namespace Deck.App.Themes;

/// <summary>A blurred, darkened copy of a monitor's desktop picture, and the theme made from its colours.</summary>
public sealed record WallpaperLook(BitmapSource Frost, ColourTheme Theme);

/// <summary>Keeps the look of each monitor's desktop picture. Pictures are read away from the UI thread and never leave the PC.</summary>
public sealed class Wallpaper : IDisposable
{
    private const int Width = 160;
    private readonly IMonitorService monitors;
    private readonly Dispatcher dispatcher;
    private readonly Log log;
    private Dictionary<string, (string Source, WallpaperLook Look)> looks = [];
    private bool isReading;
    private bool isStale;

    public Wallpaper(IMonitorService monitors, Dispatcher dispatcher, Log log)
    {
        (this.monitors, this.dispatcher, this.log) = (monitors, dispatcher, log);
        monitors.Changed += Refresh;
        SystemEvents.UserPreferenceChanged += OnWindowsChanged;
        Refresh();
    }

    public event Action? Changed;

    /// <summary>The colours of the main monitor's picture.</summary>
    public ColourTheme? Theme => monitors.Current.FirstOrDefault(m => m.IsPrimary) is { } main ? On(main)?.Theme : null;

    public WallpaperLook? On(MonitorInfo monitor) => looks.TryGetValue(monitor.Id, out var known) ? known.Look : null;

    /// <summary>Looks whether a picture has changed. Nothing is read again unless one has.</summary>
    public async void Refresh()
    {
        isStale = true;
        if (isReading)
            return;
        isReading = true;
        while (isStale)
        {
            isStale = false;
            var (wanted, before) = (monitors.Current, looks);
            var after = await Task.Run(() => Read(wanted, before));
            if (after.Count == before.Count && after.All(l => before.TryGetValue(l.Key, out var old) && old.Source == l.Value.Source))
                continue;
            looks = after;
            Changed?.Invoke();
        }

        isReading = false;
    }

    public void Dispose()
    {
        monitors.Changed -= Refresh;
        SystemEvents.UserPreferenceChanged -= OnWindowsChanged;
    }

    /// <summary>Makes the look from a picture file, cut to a screen's shape as Windows does when it fills the screen.</summary>
    public static WallpaperLook FromFile(string path, double screenShape)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var picture = new BitmapImage();
        picture.BeginInit();
        (picture.CacheOption, picture.DecodePixelWidth, picture.StreamSource) = (BitmapCacheOption.OnLoad, Width, file);
        picture.EndInit();

        var (width, height) = ((double)picture.PixelWidth, (double)picture.PixelHeight);
        var (w, h) = width / height > screenShape ? (height * screenShape, height) : (width, width / screenShape);
        var cut = new Int32Rect((int)((width - w) / 2), (int)((height - h) / 2), Math.Max(1, (int)w), Math.Max(1, (int)h));
        var pixels = new FormatConvertedBitmap(new CroppedBitmap(picture, cut), PixelFormats.Bgr32, null, 0);
        var data = new byte[cut.Width * cut.Height * 4];
        pixels.CopyPixels(data, cut.Width * 4, 0);
        return Make(data, cut.Width, cut.Height);
    }

    private static WallpaperLook Make(byte[] data, int width, int height)
    {
        var soft = WallpaperTones.Darken(WallpaperTones.Blur(data, width, height, 5, 3));
        var frost = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, soft, width * 4);
        frost.Freeze();
        return new(frost, WallpaperTones.Theme(data));
    }

    private void OnWindowsChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.General)
            dispatcher.BeginInvoke(Refresh);
    }

    private Dictionary<string, (string Source, WallpaperLook Look)> Read(IReadOnlyList<MonitorInfo> wanted, Dictionary<string, (string Source, WallpaperLook Look)> before)
    {
        var after = new Dictionary<string, (string Source, WallpaperLook Look)>();
        foreach (var monitor in wanted)
        {
            try
            {
                var (path, colour) = DesktopPicture.For(monitor);
                var shape = monitor.Bounds.Width / (double)monitor.Bounds.Height;
                var source = path is null ? colour.ToString() : $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}|{shape:0.###}";
                after[monitor.Id] = before.TryGetValue(monitor.Id, out var old) && old.Source == source ? old
                    : (source, path is null ? Make([colour.B, colour.G, colour.R, 255], 1, 1) : FromFile(path, shape));
            }
            catch (Exception problem)
            {
                // Any picture Windows can show but Deck cannot read leaves the plain theme.
                log.Error("Desktop picture", problem);
            }
        }

        return after;
    }
}

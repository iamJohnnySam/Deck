using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Deck.App.Platform;
using Deck.Core.Pill;
using Windows.Media.Control;

namespace Deck.App.Pill;

/// <summary>What a player on this PC is playing.</summary>
public sealed record Track(string Title, string? Artist, bool IsPlaying, object? Cover = null);

public interface IMusic
{
    Track? Current { get; }
    void Previous();
    void Toggle();
    void Next();
}

public sealed class MusicCards(IMusic music, Func<bool> isOn) : IPillSource
{
    private static readonly TimeSpan KeptAfterPause = TimeSpan.FromSeconds(30);
    private static readonly IReadOnlyList<PillButton> Playing = [new("previous", "Previous", "\uE892"), new("toggle", "Pause", "\uE769"), new("next", "Next", "\uE893")];
    private static readonly IReadOnlyList<PillButton> Paused = [new("previous", "Previous", "\uE892"), new("toggle", "Play", "\uE768"), new("next", "Next", "\uE893")];

    /// <summary>Long ago at first, so a player that was already paused when Deck started is not news.</summary>
    private TimeSpan? playedAt;

    public IEnumerable<PillCard> Cards(TimeSpan now)
    {
        if (!isOn() || music.Current is not { Title.Length: > 0 } track)
            return [];
        if (track.IsPlaying)
            playedAt = now;
        if (playedAt is null || now - playedAt >= KeptAfterPause)
            return [];
        return [new("music", "\uEC4F", track.Title, PillUrgency.Quiet)
        {
            Detail = string.IsNullOrWhiteSpace(track.Artist) ? null : track.Artist, Picture = track.Cover, Buttons = track.IsPlaying ? Playing : Paused,
        }];
    }

    public void Press(string card, string button)
    {
        switch (button)
        {
            case "previous": music.Previous(); break;
            case "toggle": music.Toggle(); break;
            case "next": music.Next(); break;
        }
    }
}

/// <summary>Follows the player that Windows itself shows, whichever program it is in. Nothing it says is kept or sent.</summary>
public sealed class WindowsMusic : IMusic
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Log log;
    private GlobalSystemMediaTransportControlsSessionManager? manager;
    private GlobalSystemMediaTransportControlsSession? session;
    private bool isReading;
    private bool isStale;

    public WindowsMusic(Log log)
    {
        this.log = log;
        _ = ConnectAsync();
    }

    public Track? Current { get; private set; }

    public void Previous() => Send(s => s.TrySkipPreviousAsync().AsTask());
    public void Toggle() => Send(s => s.TryTogglePlayPauseAsync().AsTask());
    public void Next() => Send(s => s.TrySkipNextAsync().AsTask());

    private async Task ConnectAsync()
    {
        try
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            manager.CurrentSessionChanged += (_, _) => dispatcher.BeginInvoke(Follow);
            Follow();
        }
        catch (Exception problem)
        {
            // Some editions of Windows have no media features. The pill does without music there.
            log.Error("Music", problem);
        }
    }

    private void Follow()
    {
        try
        {
            if (session is not null)
            {
                session.MediaPropertiesChanged -= OnChanged;
                session.PlaybackInfoChanged -= OnChanged;
            }

            session = manager!.GetCurrentSession();
            if (session is not null)
            {
                session.MediaPropertiesChanged += OnChanged;
                session.PlaybackInfoChanged += OnChanged;
            }
        }
        catch (Exception problem) when (problem is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // The player closed in the meantime.
            session = null;
        }

        Read();
    }

    private void OnChanged(object sender, object e) => dispatcher.BeginInvoke(Read);

    /// <summary>One reading at a time, and once more when something changed during it.</summary>
    private async void Read()
    {
        isStale = true;
        if (isReading)
            return;
        isReading = true;
        while (isStale)
        {
            isStale = false;
            Current = await ReadAsync(session);
        }

        isReading = false;
    }

    private static async Task<Track?> ReadAsync(GlobalSystemMediaTransportControlsSession? from)
    {
        if (from is null)
            return null;
        try
        {
            var about = await from.TryGetMediaPropertiesAsync();
            var isPlaying = from.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return about is null ? null : new(about.Title ?? "", about.Artist, isPlaying, await CoverAsync(about.Thumbnail));
        }
        catch (Exception)
        {
            // The player closed, or gave nothing readable. The next change brings another try.
            return null;
        }
    }

    private static async Task<BitmapImage?> CoverAsync(Windows.Storage.Streams.IRandomAccessStreamReference? from)
    {
        if (from is null)
            return null;
        try
        {
            using var stream = await from.OpenReadAsync();
            using var copy = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(copy);
            copy.Position = 0;
            var picture = new BitmapImage();
            picture.BeginInit();
            (picture.CacheOption, picture.DecodePixelHeight, picture.StreamSource) = (BitmapCacheOption.OnLoad, 80, copy);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception)
        {
            // A track without a readable cover still has a title.
            return null;
        }
    }

    private async void Send(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> command)
    {
        try
        {
            if (session is not null)
                await command(session);
        }
        catch (Exception problem)
        {
            log.Error("Music", problem);
        }
    }
}

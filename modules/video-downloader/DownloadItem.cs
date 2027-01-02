using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deck.Modules.VideoDownloader;

public enum DownloadState { Looking, Asking, Waiting, Downloading, Done, Stopped, Failed }

/// <summary>An item as it is kept on disk.</summary>
public sealed record SavedItem(VideoSource Source, string Quality, string Folder, string Title, bool? Whole, int Count, string? File, [property: JsonConverter(typeof(JsonStringEnumConverter<DownloadState>))] DownloadState State, string Detail, string Error = "");

/// <summary>One line in the list of downloads.</summary>
public sealed partial class DownloadItem(VideoSource source, string quality, string folder, DownloadQueue queue) : ObservableObject
{
    public VideoSource Source { get; } = source;
    public string Quality { get; } = quality;

    /// <summary>Where it is saved.</summary>
    public string Folder { get; } = folder;

    /// <summary>An incognito download. It is never written to the list on disk, and leaves the list when it ends.</summary>
    public bool IsPrivate => Source.IsPrivate;
    public string About => IsPrivate ? $"{Quality}, incognito" : Quality;

    /// <summary>Its own folder for unfinished files.</summary>
    public string WorkName { get; } = Guid.NewGuid().ToString("N");

    /// <summary>All of a playlist, one video, or null when that is not known yet.</summary>
    public bool? Whole { get; set; } = source.IsStream ? false : null;
    public int Count { get; set; } = 1;

    /// <summary>The finished file, or the first of several.</summary>
    public string? File { get; set; }
    public CancellationTokenSource? Running { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = source.Name ?? source.Title ?? source.Link;

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    /// <summary>Everything that yt-dlp said about a failure, to send to whoever can fix it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; set; } = "";

    public bool HasError => Error.Length > 0;

    /// <summary>From 0 to 1.</summary>
    [ObservableProperty]
    public partial double Level { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(IsDownloading), nameof(IsAsking), nameof(CanChooseOne), nameof(IsDone), nameof(CanPlay), nameof(CanRetry), nameof(CanRemove), nameof(AllText))]
    public partial DownloadState State { get; set; }

    public bool IsActive => State is DownloadState.Looking or DownloadState.Waiting or DownloadState.Downloading;
    public bool IsDownloading => State == DownloadState.Downloading;
    public bool IsAsking => State == DownloadState.Asking;
    public bool CanChooseOne => IsAsking && VideoProbe.NamesOneVideo(Source.Link);
    public bool IsDone => State == DownloadState.Done;
    public bool CanPlay => IsDone && Whole != true;
    public bool CanRetry => State is DownloadState.Stopped or DownloadState.Failed;
    public bool CanRemove => !IsActive;
    public string AllText => Count >= YtDlpArguments.MostCounted ? "All of them" : $"All {Count}";

    public SavedItem Save() => new(Source, Quality, Folder, Title, Whole, Count, File, State, Detail, Error);

    [RelayCommand]
    private void Cancel() => Running?.Cancel();

    [RelayCommand]
    private void Retry() => queue.Start(this);

    [RelayCommand]
    private void Choose(string which)
    {
        Whole = which == "all";
        queue.Start(this);
    }

    [RelayCommand]
    private void CopyError() => System.Windows.Clipboard.SetDataObject(Error, true);

    [RelayCommand]
    private void Remove() => queue.Remove(this);

    [RelayCommand]
    private void Play() => queue.Open(this, play: true);

    [RelayCommand]
    private void Show() => queue.Open(this, play: false);
}

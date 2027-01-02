using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deck.Modules.VideoDownloader;

/// <summary>A quality that a video really has.</summary>
/// <param name="Name">What is asked for, such as 720p.</param>
public sealed record FoundQuality(string Name, string Label);

/// <summary>A video that was detected, or a whole playlist, ready to be saved.</summary>
/// <param name="Count">How many videos a whole playlist has.</param>
public sealed record FoundVideo(VideoSource Source, string Label, IReadOnlyList<FoundQuality> Qualities, bool IsWhole = false, int Count = 1);

/// <summary>Finds the videos behind an address and the qualities each one has, before anything is downloaded. Nothing here is written to disk.</summary>
/// <param name="work">A folder for a cookies file while yt-dlp runs.</param>
/// <param name="choices">What to offer for a playlist, as its videos are not looked at one by one.</param>
/// <param name="preferred">The one of those that is chosen at first.</param>
public sealed partial class Detection(IStreamBrowser browser, IVideoTool tool, Func<Helpers> helpers, string work, IReadOnlyList<string> choices, Func<string> preferred) : ObservableObject
{
    private const int MostVideos = 8;
    private const int MostLog = 200;
    private readonly IReadOnlyList<FoundQuality> upTo = [.. choices.Select(c => new FoundQuality(c, c.EndsWith('p') ? $"Up to {c}" : c))];
    private CancellationTokenSource? running;

    public ObservableCollection<FoundVideo> Found { get; } = [];

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasFound { get; private set; }

    /// <summary>What the page loaded and what yt-dlp said, kept in memory until the next time.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLog))]
    public partial string Log { get; private set; } = "";

    public bool HasLog => Log.Length > 0;

    /// <summary>A playlist's videos are named after their own titles.</summary>
    public bool HasName => Selected?.IsWhole == false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasName))]
    public partial FoundVideo? Selected { get; set; }

    [ObservableProperty]
    public partial FoundQuality? Quality { get; set; }

    /// <summary>The name of the file to save, without its ending.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = "";

    partial void OnSelectedChanged(FoundVideo? value)
    {
        Quality = value?.Qualities.FirstOrDefault(q => q.Name == preferred() && ReferenceEquals(value.Qualities, upTo)) ?? value?.Qualities[0];
        Name = value?.Source.Title ?? "";
    }

    public async Task DetectAsync(string link, bool isPrivate)
    {
        if (IsBusy)
            return;
        Clear();
        IsBusy = true;
        using var stop = running = new CancellationTokenSource();
        try
        {
            var page = new VideoSource(link, IsPrivate: isPrivate);
            var (sources, known) = await FindAsync(page, stop.Token);
            string? problem = null;
            foreach (var source in sources.Take(MostVideos))
            {
                Status = "Looking at the qualities";
                var (json, why) = source == page && known is { } answer ? answer : await LookAsync(source, stop.Token);
                problem = why ?? problem;
                // A page is only worth offering when yt-dlp can read it; a stream was seen playing.
                if (json is null && !source.IsStream)
                    continue;
                if (json is not null && !source.IsStream && VideoProbe.Read(json) is { IsPlaylist: true } list)
                {
                    AddPlaylist(source, list, VideoProbe.Entries(json));
                    continue;
                }

                var title = source.Title ?? (json is null ? "" : VideoProbe.Read(json).Title);
                Found.Add(new(source with { Title = title }, Label(source, title, Found.Count + 1), source.IsSound ? [Sound] : [.. Qualities(json), Sound]));
            }

            HasFound = Found.Count > 0;
            Selected = Found.FirstOrDefault(f => !f.IsWhole && VideoProbe.NamesOneVideo(link) && IsNamedBy(link, f)) ?? Found.FirstOrDefault();
            Status = Found.Count switch
            {
                > 0 when Found[0].IsWhole => $"Found a playlist of {Amount(Found[0].Count)}. Choose all of it, or one video.",
                0 when problem is null || problem.StartsWith("No video", StringComparison.Ordinal) => "No video was found. If the page needs a click to play, detect again and choose Show the page.",
                0 => problem,
                1 => "Found 1 video",
                _ => $"Found {Found.Count} videos",
            };
        }
        catch (OperationCanceledException)
        {
            Status = "Cancelled";
        }
        catch (Exception e)
        {
            Write(e.Message);
            Status = e is DownloadException ? e.Message : $"The page could not be looked at. ({e.Message})";
        }
        finally
        {
            running = null;
            IsBusy = false;
        }
    }

    /// <summary>The chosen video under the chosen name, or null when there is none.</summary>
    public (VideoSource Source, string Quality, FoundVideo Video)? Chosen =>
        Selected is { } video && Quality is { } quality ? (video.Source with { Name = !video.IsWhole && Name.Trim() is { Length: > 0 } name ? name : null }, quality.Name, video) : null;

    public void Clear()
    {
        Found.Clear();
        (Selected, HasFound, Status, Log) = (null, false, "", "");
    }

    [RelayCommand]
    private void Cancel() => running?.Cancel();

    [RelayCommand]
    private void ShowPage() => browser.ShowPage();

    [RelayCommand]
    private void CopyLog() => System.Windows.Clipboard.SetDataObject(Log, true);

    /// <summary>
    /// Asks yt-dlp about the page while the browser plays it. A site that yt-dlp knows needs no more watching.
    /// What yt-dlp said about the page comes back too, so that it is not asked twice.
    /// </summary>
    private async Task<(IReadOnlyList<VideoSource> Sources, (string? Json, string? Problem)? Known)> FindAsync(VideoSource page, CancellationToken cancel)
    {
        var link = page.Link;
        if (StreamFinder.Find(new(link, 200, "", 0, null)) is not null)
            return ([page], null);
        Status = "Playing the page out of sight to find its video";
        using var both = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var asking = LookAsync(page, both.Token);
        var watching = browser.WatchAsync(link, Write, both.Token);
        try
        {
            if (await Task.WhenAny(asking, watching) == asking && await asking is { Json: { } json } known && VideoProbe.KnowsSite(json))
            {
                Write("yt-dlp knows this site");
                return ([page], known);
            }

            var seen = await watching;
            if (seen.Found.Count == 0)
            {
                Write("The page played no videos");
                return ([page], await asking);
            }

            return (Streams(page, seen), null);
        }
        finally
        {
            // Whichever is still at it stops, and is waited for, so that nothing of it is left behind.
            await both.CancelAsync();
            await Task.WhenAll(asking, watching).ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private IReadOnlyList<VideoSource> Streams(VideoSource page, PageVideos seen)
    {
        Write($"The page played {seen.Found.Count} videos");
        return [.. seen.Found.Select(f => new VideoSource(f.Link, f.Referer ?? page.Link, seen.Title, seen.UserAgent, f.IsSound, page.IsPrivate)
        {
            Cookies = seen.Cookies.GetValueOrDefault(f.Link) ?? "",
        })];
    }

    private async Task<(string? Json, string? Problem)> LookAsync(VideoSource source, CancellationToken cancel)
    {
        string? json = null, problem = null;
        List<string> said = [];
        var folder = Path.Combine(work, Guid.NewGuid().ToString("N"));
        int code;
        try
        {
            code = await tool.RunAsync(YtDlpArguments.Probe(source, helpers(), CookiesIn(folder, source)), line => json = line.StartsWith('{') ? line : json, line =>
            {
                lock (said)
                    said.Add(line);
                problem = YtDlpOutput.Problem(line) ?? problem;
            }, cancel);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }

        foreach (var line in said)
            Write(line);
        return code == 0 ? (json, problem) : (null, problem);
    }

    /// <summary>Writes a source's cookies to a file for yt-dlp. Null when it has none.</summary>
    public static string? CookiesIn(string folder, VideoSource source)
    {
        if (source.Cookies.Length == 0)
            return null;
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "cookies.txt");
        File.WriteAllText(file, source.Cookies);
        return file;
    }

    private void AddPlaylist(VideoSource source, VideoProbe list, IReadOnlyList<PlaylistVideo> videos)
    {
        Found.Add(new(source with { Title = list.Title }, $"Whole playlist: {list.Title} ({Amount(list.Count)})", upTo, true, list.Count));
        foreach (var video in videos)
            Found.Add(new(new(video.Link, Title: video.Title, IsPrivate: source.IsPrivate), $"{Found.Count}. {video.Title}", upTo));
    }

    private static string Amount(int count) => count >= YtDlpArguments.MostCounted ? $"{count} videos or more" : $"{count} videos";

    /// <summary>True for the video that was open when the link of a playlist was copied.</summary>
    private static bool IsNamedBy(string link, FoundVideo found) => VideoId().Match(found.Source.Link) is { Success: true } own && VideoId().Match(link) is { Success: true } asked && own.Groups[1].Value == asked.Groups[1].Value;

    [GeneratedRegex(@"(?:[?&]v=|youtu\.be/|/shorts/)([\w-]+)")]
    private static partial Regex VideoId();

    private static FoundQuality Sound => new(YtDlpArguments.SoundOnly, YtDlpArguments.SoundOnly);

    private static IEnumerable<FoundQuality> Qualities(string? json) => json is null ? [new("Best", "Best")] : VideoProbe.Qualities(json).Prepend(new("Best", "Best"));

    private static string Label(VideoSource source, string title, int number) =>
        !source.IsStream && title.Length > 0 ? $"{number}. {title}" : $"{number}. {Uri.UnescapeDataString(new Uri(source.Link).Segments[^1]).Trim('/')} from {new Uri(source.Link).Host}";

    private void Write(string line)
    {
        var lines = Log.Length == 0 ? [] : Log.Split(Environment.NewLine);
        Log = string.Join(Environment.NewLine, lines.Append($"{DateTime.Now:HH:mm:ss} {line}").TakeLast(MostLog));
    }
}

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Deck.Modules.VideoDownloader;

/// <summary>A problem in words for the user.</summary>
public sealed class DownloadException(string message) : Exception(message);

/// <summary>Runs yt-dlp. Each line of its output and of its errors is given as it comes, on any thread.</summary>
public interface IVideoTool
{
    /// <summary>Returns the exit code. Stops the program when cancelled.</summary>
    Task<int> RunAsync(IReadOnlyList<string> arguments, Action<string> output, Action<string> error, CancellationToken cancel);
}

/// <summary>The list of downloads, two at a time. Everything here runs on the thread of the user interface.</summary>
/// <param name="root">Deck's folder for unfinished files and the list.</param>
/// <param name="onUi">Runs something on the thread of the user interface.</param>
public sealed class DownloadQueue(IVideoTool tool, Func<Helpers> helpers, string root, Action<Action> onUi)
{
    private const int MostKept = 30;
    private const int MostErrorLines = 40;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly SemaphoreSlim turns = new(2);
    private string WorkRoot => Path.Combine(root, "unfinished");
    private string ListFile => Path.Combine(root, "downloads.json");

    public ObservableCollection<DownloadItem> Items { get; } = [];

    /// <summary>Raised when an incognito download was saved and has left the list.</summary>
    public event Action? SavedPrivately;

    /// <summary>Raised when yt-dlp could not get a page's video, but a browser that plays the page may.</summary>
    public event Action<DownloadItem>? NeedsBrowser;

    public bool IsBusy => Items.Any(i => i.IsActive);

    /// <summary>Raised when an item was added, removed or went on to something else.</summary>
    public event Action? Changed;

    /// <param name="whole">All of a playlist or one video, or null to look first.</param>
    /// <param name="count">How many videos a whole playlist has.</param>
    public DownloadItem Add(VideoSource source, string quality, string folder, bool? whole = null, int count = 1)
    {
        var item = new DownloadItem(source, quality, folder, this) { Count = count };
        item.Whole ??= whole;
        Items.Insert(0, item);
        foreach (var old in Items.Skip(MostKept).Where(i => i.CanRemove).ToList())
            Remove(old);
        Start(item);
        return item;
    }

    public void Start(DownloadItem item)
    {
        if (!item.IsActive || item.Running is null)
            _ = RunAsync(item);
    }

    /// <summary>Takes an item off the list. A finished video stays where it is.</summary>
    public void Remove(DownloadItem item)
    {
        Items.Remove(item);
        ClearWork(item);
        Save();
    }

    public void StopAll()
    {
        foreach (var item in Items.ToList())
            item.Running?.Cancel();
    }

    public void Open(DownloadItem item, bool play)
    {
        if (item.File is not { } file || !File.Exists(file))
        {
            item.Detail = "The file is no longer there.";
            return;
        }

        using var opened = play
            ? Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })
            : Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
    }

    public async Task RunAsync(DownloadItem item)
    {
        using var running = item.Running = new CancellationTokenSource();
        var cancel = running.Token;
        List<string> said = [];
        item.Error = "";
        var needsBrowser = false;
        try
        {
            Move(item, item.Whole is null ? DownloadState.Looking : DownloadState.Waiting, item.Whole is null ? "Looking for the video" : "Waiting");
            await turns.WaitAsync(cancel);
            try
            {
                if (item.Whole is null && await AskFirstAsync(item, said, cancel))
                    return;
                await DownloadAsync(item, said, cancel);
            }
            finally
            {
                turns.Release();
            }

            ClearWork(item);
            if (item.IsPrivate)
            {
                Remove(item);
                SavedPrivately?.Invoke();
            }
        }
        catch (OperationCanceledException)
        {
            ClearWork(item);
            Move(item, DownloadState.Stopped, "Cancelled");
            if (item.IsPrivate)
                Remove(item);
        }
        catch (Exception e)
        {
            // The unfinished file stays, so that Retry goes on from there. It has the title in its name, so an incognito one goes.
            if (item.IsPrivate)
                ClearWork(item);
            needsBrowser = item.Whole is null && item.Source.IsPage && YtDlpOutput.MayBeDetected(e.Message);
            item.Error = Report(item, said, e);
            Move(item, DownloadState.Failed, e is DownloadException ? e.Message : $"It could not be downloaded. ({e.Message})");
        }
        finally
        {
            item.Running = null;
        }

        if (needsBrowser)
            NeedsBrowser?.Invoke(item);
    }

    /// <summary>What to send to whoever can fix it: the address, and the end of what yt-dlp said.</summary>
    private static string Report(DownloadItem item, List<string> said, Exception problem)
    {
        lock (said)
            return string.Join(Environment.NewLine, [$"Link: {item.Source.Link}", .. item.Source.Page is { } page ? [$"Page: {page}"] : Array.Empty<string>(),
                $"Quality: {item.Quality}", $"Problem: {problem.Message}", .. said.TakeLast(MostErrorLines)]);
    }

    /// <summary>Keeps a line that yt-dlp wrote about a problem, and returns what it means to the user.</summary>
    private static string? Hear(List<string> said, string line)
    {
        lock (said)
            said.Add(line);
        return YtDlpOutput.Problem(line);
    }

    /// <summary>Finds out what is there. True when it is a playlist, which waits for an answer.</summary>
    private async Task<bool> AskFirstAsync(DownloadItem item, List<string> said, CancellationToken cancel)
    {
        var answer = "";
        string? problem = null;
        var code = await tool.RunAsync(YtDlpArguments.Probe(item.Source, helpers()), line => answer = line.StartsWith('{') ? line : answer,
            line => problem = Hear(said, line) ?? problem, cancel);
        if (code != 0 || answer.Length == 0)
            throw new DownloadException(problem ?? YtDlpOutput.NoVideo);
        var found = VideoProbe.Read(answer);
        if (found.Title.Length > 0 && item.Source.Name is null)
            item.Title = found.Title;
        if (found.Count == 0)
            throw new DownloadException(YtDlpOutput.NoVideo);
        item.Count = found.Count;
        if (!found.IsPlaylist)
        {
            item.Whole = false;
            return false;
        }

        Move(item, DownloadState.Asking, found.HasMore ? $"A playlist of {found.Count} videos or more" : $"A playlist of {found.Count} videos");
        return true;
    }

    private async Task DownloadAsync(DownloadItem item, List<string> said, CancellationToken cancel)
    {
        item.Level = 0;
        Move(item, DownloadState.Downloading, "Starting");
        var whole = item.Whole == true;
        Directory.CreateDirectory(item.Folder);
        var work = Path.Combine(WorkRoot, item.WorkName);
        Directory.CreateDirectory(work);

        var cookies = Detection.CookiesIn(work, item.Source);
        List<string> files = [];
        string? problem = null;
        int code;
        try
        {
            code = await tool.RunAsync(YtDlpArguments.Download(item.Source, item.Quality, whole, item.Folder, work, helpers(), cookies), line =>
            {
                switch (YtDlpOutput.Read(line))
                {
                    case FileLine done:
                        lock (files)
                            files.Add(done.File);
                        break;
                    case TitleLine title when !whole && !item.Source.IsStream && item.Source.Name is null:
                        onUi(() => item.Title = title.Title);
                        break;
                    case ProgressLine progress:
                        onUi(() => Show(item, progress));
                        break;
                }
            }, line => problem = Hear(said, line) ?? problem, cancel);
        }
        finally
        {
            if (cookies is not null)
                File.Delete(cookies);
        }

        if (files.Count == 0)
            throw new DownloadException(problem ?? "No video was saved.");
        item.File = files[0];
        item.Level = 1;
        Move(item, DownloadState.Done, !whole ? "Saved"
            : code == 0 ? $"{files.Count} videos saved" : $"{files.Count} of {item.Count} videos saved. {problem}");
    }

    private static void Show(DownloadItem item, ProgressLine progress)
    {
        if (!item.IsDownloading)
            return;
        item.Level = progress.Level ?? 0;
        List<string> parts = [];
        if (item.Whole == true && progress.Number is { } number)
            parts.Add($"{number} of {item.Count}");
        parts.Add(progress.IsSound ? "Sound" : "Video");
        if (progress.Level is { } level)
            parts.Add($"{level:P0}");
        if (progress.BytesPerSecond is { } speed)
            parts.Add($"{speed / 1_000_000:0.0} MB/s");
        item.Detail = string.Join(", ", parts);
    }

    private void Move(DownloadItem item, DownloadState state, string detail)
    {
        (item.State, item.Detail) = (state, detail);
        Save();
    }

    /// <summary>Reads the list from the last time. What was not finished can be tried again.</summary>
    public void Load()
    {
        try
        {
            if (Directory.Exists(WorkRoot))
                Directory.Delete(WorkRoot, recursive: true);
            if (!File.Exists(ListFile))
                return;
            foreach (var saved in JsonSerializer.Deserialize<List<SavedItem>>(File.ReadAllText(ListFile), Json) ?? [])
            {
                var finished = saved.State is DownloadState.Done or DownloadState.Failed or DownloadState.Stopped;
                Items.Add(new(saved.Source, saved.Quality, saved.Folder, this)
                {
                    Title = saved.Title, Whole = saved.Whole, Count = saved.Count, File = saved.File, Error = saved.Error,
                    State = finished ? saved.State : DownloadState.Stopped, Detail = finished ? saved.Detail : "Stopped when Deck closed",
                });
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Only the list of earlier downloads is lost; the videos are where they were saved.
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(ListFile, JsonSerializer.Serialize(Items.Where(i => !i.IsPrivate).Select(i => i.Save()), Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }

        Changed?.Invoke();
    }

    private void ClearWork(DownloadItem item)
    {
        try
        {
            if (Path.Combine(WorkRoot, item.WorkName) is var work && Directory.Exists(work))
                Directory.Delete(work, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Cleared at the next start.
        }
    }
}

using System.IO;

namespace Deck.Modules.VideoDownloader;

/// <summary>The programs on this PC that yt-dlp works with. Node.js is only there to help with YouTube.</summary>
public sealed record Helpers(string? Ffmpeg, string? Node);

/// <summary>What yt-dlp is asked to do. An address always comes last, after "--", so it can never be read as an option.</summary>
public static class YtDlpArguments
{
    public const string SoundOnly = "Sound only";

    /// <summary>The most videos that are looked up to count a playlist.</summary>
    public const int MostCounted = 500;

    public static IReadOnlyList<string> Probe(VideoSource source, Helpers helpers, string? cookies = null) =>
        [.. Common(helpers), .. AsTheBrowser(source, cookies), "--flat-playlist", "--yes-playlist", "-I", $"1:{MostCounted}", "-J", "--", source.Link];

    public static IReadOnlyList<string> Download(VideoSource source, string quality, bool whole, string folder, string work, Helpers helpers, string? cookies = null)
    {
        var name = source.Name is { } chosen && !whole ? $"{Escape(Free(folder, FileName(chosen)))}.%(ext)s" : (source.IsStream ? $"{Escape(FileName(source.Title))} [{source.Mark}]" : "%(title).150B [%(id)s]") + "%(height& {}p|)s.%(ext)s";
        return
        [
            .. Common(helpers), .. Format(source.IsSound ? SoundOnly : quality), .. AsTheBrowser(source, cookies),
            whole ? "--yes-playlist" : "--no-playlist",
            "-P", $"home:{folder}", "-P", $"temp:{work}",
            "-o", whole ? $"%(playlist_title,playlist_id).100B/%(playlist_index)03d {name}" : name,
            "--no-mtime", "--newline", "--progress",
            "--progress-template", "download:" + YtDlpOutput.ProgressTemplate,
            "--print", "before_dl:" + YtDlpOutput.TitleMark + "%(title)s",
            "--print", "after_move:" + YtDlpOutput.FileMark + "%(filepath)s",
            "--", source.Link,
        ];
    }

    /// <summary>Many sites give a stream only to a request that looks like it came from their page.</summary>
    private static IEnumerable<string> AsTheBrowser(VideoSource source, string? cookies)
    {
        if (source.Page is { } page)
            yield return $"--referer={page}";
        if (source.UserAgent is { Length: > 0 } browser)
            yield return $"--user-agent={browser}";
        if (cookies is not null)
            yield return $"--cookies={cookies}";
        if (source.IsPrivate)
            yield return "--no-cache-dir";
    }

    /// <summary>The name, or the name with a number when the folder has a file called that, as another video must not be taken for this one.</summary>
    private static string Free(string folder, string name)
    {
        bool IsTaken(string n) => Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any(f => Path.GetFileNameWithoutExtension(f).Equals(n, StringComparison.OrdinalIgnoreCase));
        return !IsTaken(name) ? name : Enumerable.Range(2, int.MaxValue - 2).Select(i => $"{name} ({i})").First(n => !IsTaken(n));
    }

    /// <summary>A title as a file name that Windows accepts.</summary>
    private static string FileName(string? title)
    {
        var safe = string.Concat((title ?? "").Select(c => char.IsControl(c) || Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c));
        safe = string.Join(' ', safe.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (safe.Length > 100)
            safe = safe[..(char.IsHighSurrogate(safe[99]) ? 99 : 100)];
        return safe.Trim(' ', '.') is { Length: > 0 } name ? name : "Video";
    }

    /// <summary>A "%" would mean something to yt-dlp.</summary>
    private static string Escape(string name) => name.Replace("%", "%%", StringComparison.Ordinal);

    private static IEnumerable<string> Format(string quality) => quality switch
    {
        SoundOnly => ["-f", "ba/b", "-x", "--audio-format", "mp3", "--audio-quality", "0"],
        "Best" => ["-S", "res,vcodec:h264,acodec:aac,channels:2", "--merge-output-format", "mp4", "--remux-video", "mp4"],
        // The largest up to this size, or the next one up when there is none.
        _ => ["-S", $"res:{quality.TrimEnd('p')},vcodec:h264,acodec:aac,channels:2", "--merge-output-format", "mp4", "--remux-video", "mp4"],
    };

    private static IEnumerable<string> Common(Helpers helpers)
    {
        List<string> common = ["--ignore-config", "--encoding", "utf-8", "--color", "never"];
        if (helpers.Ffmpeg is { } ffmpeg)
            common.AddRange(["--ffmpeg-location", ffmpeg]);
        if (helpers.Node is { } node)
            common.AddRange(["--js-runtimes", $"node:{node}"]);
        return common;
    }
}

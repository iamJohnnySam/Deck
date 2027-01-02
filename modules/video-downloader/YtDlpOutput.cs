using System.Globalization;
using System.Text.RegularExpressions;

namespace Deck.Modules.VideoDownloader;

/// <summary>One line of yt-dlp's output that says something.</summary>
public abstract record ToolLine;

public sealed record TitleLine(string Title) : ToolLine;

/// <summary>A finished file, where it was saved.</summary>
public sealed record FileLine(string File) : ToolLine;

/// <param name="Level">From 0 to 1, or null when the size is not known.</param>
/// <param name="IsSound">True while the sound is fetched apart from the picture.</param>
/// <param name="Number">Which video of a playlist this is.</param>
public sealed record ProgressLine(double? Level, double? BytesPerSecond, bool IsSound, int? Number) : ToolLine;

public static partial class YtDlpOutput
{
    public const string TitleMark = "DECK-TITLE ";
    public const string FileMark = "DECK-FILE ";
    private const string ProgressMark = "DECK-PROGRESS ";

    public const string ProgressTemplate = ProgressMark
        + "%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(info.vcodec)s|%(info.playlist_index)s";

    public const string NoVideo = "No video was found on this page.";
    public const string OnlyBrowsers = "The site only lets a real browser in. Paste the link and choose Detect, then Show the page if it asks you to confirm anything.";
    public const string Refused = "The site refused, which often means that the stream's address has expired. Detect it again.";

    /// <summary>True for a problem that a browser may not have, so that playing the page can still find the video.</summary>
    public static bool MayBeDetected(string problem) => problem is NoVideo or OnlyBrowsers or Refused;

    public static ToolLine? Read(string line)
    {
        if (line.StartsWith(TitleMark, StringComparison.Ordinal))
            return new TitleLine(line[TitleMark.Length..]);
        if (line.StartsWith(FileMark, StringComparison.Ordinal))
            return new FileLine(line[FileMark.Length..]);
        if (!line.StartsWith(ProgressMark, StringComparison.Ordinal) || line[ProgressMark.Length..].Split('|') is not [var done, var total, var guess, var speed, var picture, var number])
            return null;
        var size = Number(total) ?? Number(guess);
        return new ProgressLine(Number(done) is { } d && size > 0 ? Math.Clamp(d / size.Value, 0, 1) : null, Number(speed), picture == "none", (int?)Number(number));
    }

    /// <summary>The problem in an error line, in words for the user, or null for any other line.</summary>
    public static string? Problem(string line)
    {
        const string mark = "ERROR: ";
        if (!line.StartsWith(mark, StringComparison.Ordinal))
            return null;
        var text = Source().Replace(line[mark.Length..], "");
        bool Says(string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (Says("DRM"))
            return "This video is copy-protected, so it cannot be downloaded.";
        if (Says("Unsupported URL"))
            return NoVideo;
        if (Says("sign in") || Says("log in") || Says("login required") || Says("--cookies"))
            return "The site asks for a sign-in for this video, which Deck does not do.";
        if (Says("getaddrinfo") || Says("timed out"))
            return "The site could not be reached. Check the internet connection.";
        if (Says("anti-bot"))
            return OnlyBrowsers;
        if (Says("HTTP Error 403") || Says("HTTP Error 410"))
            return Refused;
        return $"{text.Split(". ")[0].TrimEnd('.')}. If other videos fail too, right-click Video downloader and choose Update yt-dlp.";
    }

    private static double? Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>The "[youtube] abc123: " that errors start with.</summary>
    [GeneratedRegex(@"\A\[[^\]]+\] (\S+: )?")]
    private static partial Regex Source();
}

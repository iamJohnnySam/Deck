using System.Globalization;
using System.Text.RegularExpressions;

namespace Deck.Modules.VideoDownloader;

/// <summary>Something that a page loaded.</summary>
/// <param name="Referer">The page that asked for it, which may be a player inside the page.</param>
public sealed record Loaded(string Link, int Status, string ContentType, long Size, string? Referer);

/// <summary>A video file or stream that a page played.</summary>
public sealed record Caught(string Link, bool IsStream, bool IsSound, long Size, string? Referer);

/// <summary>
/// Decides which of the things a page loads are videos. It goes by what every streaming site has in common, and knows no site
/// by name. The add-on for Edge has the same rules in find.js.
/// </summary>
public static partial class StreamFinder
{
    private const int SmallestFile = 200 * 1024;

    public static Caught? Find(Loaded one)
    {
        if (one.Status is not (200 or 206) || !Uri.TryCreate(one.Link, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return null;
        var kind = one.ContentType.Split(';')[0].Trim().ToLowerInvariant();
        if (StreamKind().IsMatch(kind) || StreamName().IsMatch(uri.AbsolutePath))
            return new(one.Link, true, false, 0, one.Referer);
        if (PieceName().IsMatch(uri.AbsolutePath) || kind is "video/mp2t" or "video/iso.segment" || !(kind.StartsWith("video/", StringComparison.Ordinal) || kind.StartsWith("audio/", StringComparison.Ordinal)))
            return null;
        return one.Size is > 0 and < SmallestFile ? null : new(one.Link, false, kind.StartsWith("audio/", StringComparison.Ordinal), one.Size, one.Referer);
    }

    /// <summary>The whole size of a file, of which a player often asks for a part.</summary>
    public static long Size(string? contentRange, string? contentLength) =>
        long.TryParse(contentRange?.Split('/')[^1] ?? contentLength, NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0;

    /// <summary>The streams that a master playlist points to, one for each size, so that they are not taken for other videos.</summary>
    public static IReadOnlyList<string> Children(string playlist, string link)
    {
        if (!playlist.Contains("#EXT-X-STREAM-INF", StringComparison.Ordinal) || !Uri.TryCreate(link, UriKind.Absolute, out var from))
            return [];
        var lines = playlist.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var sizes = lines.Select((line, i) => line.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal) ? lines.Skip(i + 1).FirstOrDefault(l => !l.StartsWith('#')) : null);
        var others = lines.Select(l => OtherStream().Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value);
        return [.. sizes.Concat(others).Select(l => l is not null && Uri.TryCreate(from, l, out var child) ? child.AbsoluteUri : null).OfType<string>()];
    }

    /// <summary>The same file or stream, whatever its tokens are.</summary>
    public static bool IsSame(string one, string other) => one.Split('?', '#')[0] == other.Split('?', '#')[0];

    [GeneratedRegex(@"\A(application|audio|video)/(vnd\.apple\.mpegurl|x-mpegurl|mpegurl|dash\+xml)\z")]
    private static partial Regex StreamKind();

    [GeneratedRegex(@"\.(m3u8|mpd)\z", RegexOptions.IgnoreCase)]
    private static partial Regex StreamName();

    [GeneratedRegex(@"\.(ts|m4s|cmfv|cmfa|m4f|aac|vtt|key|init)\z", RegexOptions.IgnoreCase)]
    private static partial Regex PieceName();

    [GeneratedRegex(@"\A#EXT-X-(?:MEDIA|I-FRAME-STREAM-INF):.*URI=""([^""]+)""")]
    private static partial Regex OtherStream();
}

/// <summary>The videos that one page played, each once.</summary>
public sealed class CaughtList
{
    private readonly List<Caught> found = [];
    private readonly List<string> hidden = [];

    public IReadOnlyList<Caught> Found => found;

    /// <summary>True when it is one more.</summary>
    public bool Add(Caught one)
    {
        if (hidden.Any(h => StreamFinder.IsSame(h, one.Link)) || found.Any(f => StreamFinder.IsSame(f.Link, one.Link)))
            return false;
        found.Add(one);
        return true;
    }

    public void Hide(IReadOnlyList<string> children)
    {
        hidden.AddRange(children);
        found.RemoveAll(f => children.Any(c => StreamFinder.IsSame(c, f.Link)));
    }
}

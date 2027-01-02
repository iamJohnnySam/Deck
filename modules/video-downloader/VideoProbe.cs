using System.Text.Json;
using System.Text.RegularExpressions;

namespace Deck.Modules.VideoDownloader;

/// <summary>What is at an address, before anything is downloaded.</summary>
/// <param name="Count">How many videos there are.</param>
/// <param name="HasMore">True when there are more than were counted.</param>
public sealed partial record VideoProbe(string Title, int Count, bool HasMore)
{
    public bool IsPlaylist => Count > 1;

    public static VideoProbe Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException("yt-dlp said nothing about this address.");
        var count = Videos(root);
        return new(root.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String ? title.GetString()! : "", count, count >= YtDlpArguments.MostCounted);
    }

    /// <summary>True when yt-dlp has its own way to read this site, and did not just look through the page for a file.</summary>
    public static bool KnowsSite(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.TryGetProperty("extractor_key", out var key) && key.ValueKind == JsonValueKind.String && key.GetString() is not ("Generic" or "");
    }

    /// <summary>The sizes a video has, largest first, each with the speed of its best version.</summary>
    public static IReadOnlyList<FoundQuality> Qualities(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("formats", out var formats) || formats.ValueKind != JsonValueKind.Array)
            return [];
        static double Number(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
        static string Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        return [.. formats.EnumerateArray().Where(f => Text(f, "vcodec") != "none" && Number(f, "height") > 0)
            // A video filmed upright is called by its short side, as yt-dlp does.
            .GroupBy(f => Number(f, "width") is > 0 and var width ? Math.Min(width, Number(f, "height")) : Number(f, "height"))
            .OrderByDescending(g => g.Key)
            .Select(g => (Size: $"{g.Key:0}p", Speed: g.OrderByDescending(f => Text(f, "vcodec").StartsWith("avc", StringComparison.Ordinal)).ThenByDescending(f => Number(f, "tbr")).Select(f => Number(f, "tbr")).First()))
            .Select(q => new FoundQuality(q.Size, q.Speed > 0 ? $"{q.Size}, {q.Speed / 1000:0.0} Mb/s" : q.Size))];
    }

    /// <summary>True when the address names one video of the playlist, such as a YouTube video opened from a list.</summary>
    public static bool NamesOneVideo(string link) => Uri.TryCreate(link, UriKind.Absolute, out var uri)
        && (VideoInQuery().IsMatch(uri.Query) || uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase));

    /// <summary>A channel holds lists of its own, so those are counted through.</summary>
    private static int Videos(JsonElement item) => item.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array
        ? entries.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Sum(Videos) : 1;

    [GeneratedRegex(@"[?&]v=[^&]")]
    private static partial Regex VideoInQuery();
}

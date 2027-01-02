namespace Deck.Modules.VideoDownloader;

/// <summary>The address of a page with a video.</summary>
public static class VideoLink
{
    /// <summary>The full web address in what was typed or sent, or null when it is not one.</summary>
    public static string? Read(string? text)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0 || text.Any(char.IsWhiteSpace))
            return null;
        if (!text.Contains(':') && text.Contains('.'))
            text = $"https://{text}";
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri!.Host.Length > 0 ? uri.AbsoluteUri : null;
    }
}

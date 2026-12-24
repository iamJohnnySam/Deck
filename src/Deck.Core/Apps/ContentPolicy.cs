namespace Deck.Core.Apps;

/// <summary>What a panel app's page may load and reach. The browser is told, and Deck checks each request too.</summary>
public static class ContentPolicy
{
    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".htm"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".mjs"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".txt"] = "text/plain; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".ico"] = "image/x-icon",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2",
        [".ttf"] = "font/ttf",
        [".mp3"] = "audio/mpeg",
        [".ogg"] = "audio/ogg",
        [".wav"] = "audio/wav",
        [".mp4"] = "video/mp4",
        [".webm"] = "video/webm",
        [".wasm"] = "application/wasm",
    };

    /// <summary>The address of the app's own files. The ending is reserved, so it can never be a real site.</summary>
    public static string Origin(string appId) => $"https://{appId}.deck-app.invalid";

    public static string Header(AppManifest app)
    {
        var hosts = string.Concat(app.Network.Select(h => $" https://{h}"));
        var sockets = string.Concat(app.Network.Select(h => $" wss://{h}"));
        return string.Join("; ",
            "default-src 'self' data: blob:",
            "script-src 'self' 'unsafe-inline'",
            $"style-src 'self' 'unsafe-inline'{hosts}",
            $"img-src 'self' data: blob:{hosts}",
            $"media-src 'self' data: blob:{hosts}",
            $"font-src 'self' data:{hosts}",
            $"connect-src 'self' data: blob:{hosts}{sockets}",
            "worker-src 'self' blob:",
            "frame-src 'none'",
            "object-src 'none'",
            "form-action 'none'",
            "base-uri 'self'",
            "webrtc 'block'");
    }

    public static bool IsOwn(Uri uri, AppManifest app) => IsSecureHost(uri, new Uri(Origin(app.Id)).Host);

    public static bool IsAllowed(Uri uri, AppManifest app) =>
        uri.Scheme is "data" or "blob" || IsOwn(uri, app) || app.Network.Any(h => IsSecureHost(uri, h));

    /// <summary>The app's file at an address, or null when there is none inside its folder.</summary>
    public static string? FileFor(Uri uri, InstalledApp app)
    {
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (!IsOwn(uri, app.Manifest) || !path.StartsWith('/') || !AppPackage.IsSafePath(path[1..]))
            return null;
        var file = Path.Combine(app.Folder, path[1..]);
        return File.Exists(file) ? file : null;
    }

    public static string TypeOf(string file) => Types.GetValueOrDefault(Path.GetExtension(file), "application/octet-stream");

    private static bool IsSecureHost(Uri uri, string host) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.IdnHost.Equals(host, StringComparison.OrdinalIgnoreCase);
}

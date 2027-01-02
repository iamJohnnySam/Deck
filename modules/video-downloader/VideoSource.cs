using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Deck.Modules.VideoDownloader;

/// <summary>Where a video comes from: a page, or a video file or stream that the add-on saw playing on a page.</summary>
/// <param name="Page">The page that a file or stream played on, or null when the link is the page itself.</param>
/// <param name="Title">The title of that page.</param>
/// <param name="IsPrivate">An incognito download, of which nothing is written down.</param>
/// <param name="UserAgent">What the browser calls itself, as some sites give a stream only to the browser that asked for it.</param>
public sealed record VideoSource(string Link, string? Page = null, string? Title = null, string? UserAgent = null, bool IsSound = false, bool IsPrivate = false)
{
    /// <summary>The name to save it under, without its ending, or null to name it after its title.</summary>
    public string? Name { get; init; }

    /// <summary>What the page's own cookies were when it was detected, as a cookies file. They are never kept on the list.</summary>
    [JsonIgnore]
    public string Cookies { get; init; } = "";

    [JsonIgnore]
    public bool IsStream => Page is not null;

    /// <summary>True for a page, which a browser can play, and false for the address of a stream or a file.</summary>
    [JsonIgnore]
    public bool IsPage => !IsStream && StreamFinder.Find(new(Link, 200, "", 0, null)) is null;

    /// <summary>A few characters that tell this link from others, as streams are often all called the same.</summary>
    [JsonIgnore]
    public string Mark => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Link)))[..8].ToLowerInvariant();
}

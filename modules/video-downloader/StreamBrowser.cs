using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Deck.Modules.VideoDownloader;

/// <summary>What a page played, and what is needed to ask for it as the page did.</summary>
/// <param name="Cookies">The cookies for an address, as a cookies file.</param>
public sealed record PageVideos(string Title, string UserAgent, IReadOnlyList<Caught> Found, IReadOnlyDictionary<string, string> Cookies);

public interface IStreamBrowser
{
    /// <summary>Opens the page, and waits for the videos it plays.</summary>
    Task<PageVideos> WatchAsync(string link, Action<string> log, CancellationToken cancel);

    /// <summary>Brings the page into view, for one that plays only after a click. It then waits for longer.</summary>
    void ShowPage();
}

/// <summary>
/// A browser of its own, out of sight, that plays a page without sound and sees which streams it asks for. It shares nothing
/// with Edge, keeps nothing afterwards, and the page can use none of the PC: no windows, downloads, other programs or permissions.
/// </summary>
/// <param name="root">Deck's folder, for the browser's files while it runs.</param>
public sealed class StreamBrowser(string root) : IStreamBrowser
{
    private const int OutOfSight = -20000;
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan LongestInView = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(4);

    /// <summary>Players often wait for a click, and a video without sound may start by itself. Runs in the players inside a page too.</summary>
    private const string Play = """
        setInterval(() => document.querySelectorAll("video").forEach(v => { if (v.paused && !v.ended) { v.muted = true; v.play().catch(() => {}); } }), 1000);
        """;

    private string Folder => Path.Combine(root, "browser");
    private Window? window;
    private DateTime until;

    public async Task<PageVideos> WatchAsync(string link, Action<string> log, CancellationToken cancel)
    {
        ClearFolder();
        var view = new WebView2();
        window = new Window
        {
            Title = "Video downloader: play the video, and Deck will find it", Content = view, Width = 1100, Height = 720,
            Left = OutOfSight, Top = OutOfSight, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false,
        };
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Show();
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, Folder, new("--autoplay-policy=no-user-gesture-required"));
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await view.EnsureCoreWebView2Async(environment, options);
            var core = view.CoreWebView2;
            Confine(core);

            var list = new CaughtList();
            var lastFound = DateTime.MinValue;
            core.WebResourceResponseReceived += async (_, e) =>
            {
                if (Read(e) is not { } loaded || StreamFinder.Find(loaded) is not { } one || !list.Add(one))
                    return;
                lastFound = DateTime.UtcNow;
                log($"Found {loaded.Status} {loaded.ContentType} {one.Link}");
                if (!one.IsStream)
                    return;
                try
                {
                    using var body = new StreamReader(await e.Response.GetContentAsync());
                    var sizes = StreamFinder.Children(await body.ReadToEndAsync(), one.Link);
                    list.Hide(sizes);
                    if (sizes.Count > 0)
                        log($"It is a list of {sizes.Count} streams");
                }
                catch (Exception problem) when (problem is System.Runtime.InteropServices.COMException or IOException or ArgumentException or InvalidOperationException)
                {
                    log($"Its list could not be read: {problem.Message}");
                }
            };
            core.NavigationCompleted += (_, e) => log(e.IsSuccess ? "The page has loaded" : $"The page did not load: {e.WebErrorStatus} {e.HttpStatusCode}");
            await core.AddScriptToExecuteOnDocumentCreatedAsync(Play);

            until = DateTime.UtcNow + Longest;
            log($"Opening {link}");
            core.Navigate(link);
            while (!closed && DateTime.UtcNow < until && !(list.Found.Count > 0 && DateTime.UtcNow - lastFound > Settled))
                await Task.Delay(200, cancel);
            if (closed)
                throw new DownloadException("The page was closed before a video was found.");

            Dictionary<string, string> cookies = [];
            foreach (var one in list.Found)
                cookies[one.Link] = CookieFile.Write((await core.CookieManager.GetCookiesAsync(one.Link))
                    .Select(c => new Cookie(c.Domain, c.Path, c.Name, c.Value, c.IsSecure, c.IsSession ? null : c.Expires)));
            return new(core.DocumentTitle, core.Settings.UserAgent, [.. list.Found], cookies);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            throw new DownloadException("Finding streams needs Microsoft Edge WebView2, which is not on this PC.");
        }
        finally
        {
            view.Dispose();
            window?.Close();
            window = null;
            _ = ClearLaterAsync();
        }
    }

    public void ShowPage()
    {
        if (window is null)
            return;
        until = DateTime.UtcNow + LongestInView;
        var area = SystemParameters.WorkArea;
        (window.Left, window.Top) = (area.Left + Math.Max(0, (area.Width - window.Width) / 2), area.Top + Math.Max(0, (area.Height - window.Height) / 2));
        window.ShowInTaskbar = true;
        window.Activate();
    }

    private static void Confine(CoreWebView2 core)
    {
        core.IsMuted = true;
        var options = core.Settings;
        options.AreDevToolsEnabled = false;
        options.AreHostObjectsAllowed = false;
        options.IsWebMessageEnabled = false;
        options.AreDefaultScriptDialogsEnabled = false;
        options.IsPasswordAutosaveEnabled = false;
        options.IsGeneralAutofillEnabled = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        core.BasicAuthenticationRequested += (_, e) => e.Cancel = true;
        core.NavigationStarting += (_, e) => e.Cancel = VideoLink.Read(e.Uri) is null && e.Uri != "about:blank";
    }

    private static Loaded? Read(CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        try
        {
            string? Header(string name) => e.Response.Headers.Contains(name) ? e.Response.Headers.GetHeader(name) : null;
            var referer = e.Request.Headers.Contains("Referer") ? e.Request.Headers.GetHeader("Referer") : null;
            return new(e.Request.Uri, e.Response.StatusCode, Header("Content-Type") ?? "", StreamFinder.Size(Header("Content-Range"), Header("Content-Length")), referer);
        }
        catch (Exception problem) when (problem is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException)
        {
            return null; // The page has gone.
        }
    }

    /// <summary>The browser lets go of its files a little after it has closed.</summary>
    private async Task ClearLaterAsync()
    {
        for (var tries = 0; tries < 10 && window is null && !ClearFolder(); tries++)
            await Task.Delay(1000);
    }

    private bool ClearFolder()
    {
        try
        {
            if (Directory.Exists(Folder))
                Directory.Delete(Folder, recursive: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <param name="Expires">When it ends, or null for one that lasts as long as the browser.</param>
public sealed record Cookie(string Domain, string Path, string Name, string Value, bool IsSecure, DateTime? Expires);

/// <summary>Cookies in the form that yt-dlp reads.</summary>
public static class CookieFile
{
    public static string Write(IEnumerable<Cookie> cookies)
    {
        var lines = cookies.Where(c => !string.Concat(c.Domain, c.Path, c.Name, c.Value).Any(char.IsControl)).Select(c => string.Join('\t',
            c.Domain, c.Domain.StartsWith('.') ? "TRUE" : "FALSE", c.Path, c.IsSecure ? "TRUE" : "FALSE",
            (c.Expires is { } end ? new DateTimeOffset(end.ToUniversalTime()).ToUnixTimeSeconds() : 0).ToString(CultureInfo.InvariantCulture), c.Name, c.Value)).ToList();
        return lines.Count == 0 ? "" : $"# Netscape HTTP Cookie File\n{string.Join('\n', lines)}\n";
    }
}

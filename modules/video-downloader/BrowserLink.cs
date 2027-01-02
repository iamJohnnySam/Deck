using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Deck.Modules.VideoDownloader;

/// <summary>
/// Listens for the add-on in the browser, at an address that only this PC can reach. A request must carry the key that Deck
/// wrote into the add-on and come from a browser extension, so web pages cannot use it.
/// </summary>
/// <param name="download">Starts a download. Returns why it could not, in words for the user.</param>
/// <param name="greeted">Called when the add-on has been in touch.</param>
public sealed class BrowserLink(string key, Func<VideoSource, string?> download, Action greeted, int port = BrowserLink.UsualPort) : IDisposable
{
    public const int UsualPort = 47653;
    public const string KeyHeader = "X-Deck-Key";
    private const int MostBytes = 16 * 1024;
    private readonly string host = $"127.0.0.1:{port}";
    private HttpListener? listener;

    /// <summary>Returns a message for the user when it cannot listen.</summary>
    public string? Start()
    {
        if (listener is not null)
            return null;
        var starting = new HttpListener();
        starting.Prefixes.Add($"http://{host}/");
        try
        {
            starting.Start();
        }
        catch (HttpListenerException e)
        {
            starting.Close();
            return $"The Edge button cannot reach Deck, because another program uses port {port}. ({e.Message})";
        }

        listener = starting;
        _ = ListenAsync(starting);
        return null;
    }

    public void Stop()
    {
        listener?.Close();
        listener = null;
    }

    public void Dispose() => Stop();

    private async Task ListenAsync(HttpListener from)
    {
        while (from.IsListening)
        {
            try
            {
                _ = AnswerAsync(await from.GetContextAsync());
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                // It was stopped, which ends the loop, or one caller went away.
            }
        }
    }

    private async Task AnswerAsync(HttpListenerContext call)
    {
        try
        {
            var (status, message) = await ReadAsync(call.Request);
            var body = JsonSerializer.SerializeToUtf8Bytes(new { message });
            call.Response.StatusCode = (int)status;
            call.Response.ContentType = "application/json; charset=utf-8";
            call.Response.ContentLength64 = body.Length;
            await call.Response.OutputStream.WriteAsync(body);
            call.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The browser went away.
        }
    }

    private async Task<(HttpStatusCode Status, string Message)> ReadAsync(HttpListenerRequest request)
    {
        if (request.UserHostName != host || request.Headers["Origin"]?.StartsWith("chrome-extension://", StringComparison.Ordinal) != true
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(request.Headers[KeyHeader] ?? ""), Encoding.UTF8.GetBytes(key)))
            return (HttpStatusCode.Unauthorized, "This add-on is not the one Deck made. Set it up again from the Video downloader.");
        if (request.HttpMethod != "POST")
            return (HttpStatusCode.MethodNotAllowed, "");
        switch (request.Url?.AbsolutePath)
        {
            case "/hello":
                greeted();
                return (HttpStatusCode.OK, "Connected to Deck");
            case "/download":
                greeted();
                if (await SourceAsync(request) is not { } source)
                    return (HttpStatusCode.BadRequest, "Deck can only download from a web page.");
                return download(source) is { } problem ? (HttpStatusCode.Conflict, problem) : (HttpStatusCode.OK, "Sent to Deck");
            default:
                return (HttpStatusCode.NotFound, "");
        }
    }

    private static async Task<VideoSource?> SourceAsync(HttpListenerRequest request)
    {
        if (request.ContentLength64 is <= 0 or > MostBytes)
            return null;
        var body = new byte[request.ContentLength64];
        await request.InputStream.ReadExactlyAsync(body);
        try
        {
            using var sent = JsonDocument.Parse(body);
            var root = sent.RootElement;
            string? Text(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            if (root.ValueKind != JsonValueKind.Object || VideoLink.Read(Text("link")) is not { } link)
                return null;
            bool Is(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
            // A page on its own, or a file or stream with the page it played on.
            return VideoLink.Read(Text("page")) is { } page
                ? new(link, page, Text("title"), request.UserAgent, Is("sound"), Is("private")) : new(link, IsPrivate: Is("private"));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Deck.Modules.RemoteAccess;

/// <summary>
/// One end of a WebRTC link, run by a small page in a hidden WebView2. Messages to and from the other PC pass through it as text.
/// Made and used on Deck's own thread.
/// </summary>
public sealed class Peer : IPeer
{
    private const string Host = "peer.deck.invalid";

    private readonly Window window;
    private readonly CoreWebView2Environment environment;
    private readonly string folder;
    private readonly CoreWebView2Controller controller;
    private readonly Dispatcher dispatcher;
    private readonly string iceServers;
    private readonly TaskCompletionSource opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<long, TaskCompletionSource> sending = new();
    private TaskCompletionSource<string>? described;
    private TaskCompletionSource? accepted;
    private long next;
    private bool closed;

    private Peer(Window window, CoreWebView2Environment environment, string folder, CoreWebView2Controller controller, string iceServers)
    {
        (this.window, this.environment, this.folder, this.controller, this.iceServers, dispatcher) = (window, environment, folder, controller, iceServers, window.Dispatcher);
        controller.CoreWebView2.WebMessageReceived += (_, e) => OnMessage(JsonNode.Parse(e.WebMessageAsJson)!.AsObject());
    }

    public event Action<string>? Received;
    public event Action? Closed;

    /// <summary>Done when the link is open both ways.</summary>
    public Task Opened => opened.Task;

    public static async Task<Peer> StartAsync(string browserFolder, string iceServersJson)
    {
        var page = Path.Combine(browserFolder, "page");
        Directory.CreateDirectory(page);
        await using (var html = typeof(Peer).Assembly.GetManifestResourceStream("peer.html")!)
        await using (var file = File.Create(Path.Combine(page, "peer.html")))
            await html.CopyToAsync(file);

        var window = new Window { Width = 0, Height = 0, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Title = "Deck remote access" };
        var handle = new WindowInteropHelper(window).EnsureHandle();
        CoreWebView2Environment? environment = null;
        CoreWebView2Controller? controller = null;
        try
        {
            environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(browserFolder, "browser"));
            controller = await environment.CreateCoreWebView2ControllerAsync(handle);
            controller.IsVisible = false;
            var web = controller.CoreWebView2;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.AreDefaultContextMenusEnabled = false;
            web.SetVirtualHostNameToFolderMapping(Host, page, CoreWebView2HostResourceAccessKind.Deny);

            var peer = new Peer(window, environment, browserFolder, controller, iceServersJson);
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Ready(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
            {
                if (e.WebMessageAsJson.Contains("\"ready\"", StringComparison.Ordinal))
                    ready.TrySetResult();
            }

            web.WebMessageReceived += Ready;
            web.Navigate($"https://{Host}/peer.html");
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
            web.WebMessageReceived -= Ready;
            return peer;
        }
        catch
        {
            await Shut(window, environment, controller, browserFolder);
            throw;
        }
    }

    /// <summary>This end's offer, with every way to reach it.</summary>
    public Task<string> OfferAsync() => Describe(new JsonObject { ["type"] = "offer" });

    /// <summary>The answer to the other end's offer.</summary>
    public Task<string> AnswerAsync(string offer) => Describe(new JsonObject { ["type"] = "answer", ["offer"] = offer });

    public async Task AcceptAsync(string answer)
    {
        accepted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(new JsonObject { ["type"] = "accept", ["answer"] = answer });
        await accepted.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    public Task SendAsync(string json)
    {
        var id = Interlocked.Increment(ref next);
        var sent = sending[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        dispatcher.InvokeAsync(() =>
        {
            if (closed)
                sent.TrySetException(new RemoteException("The link to the other PC is closed."));
            else
                Post(new JsonObject { ["type"] = "send", ["id"] = id, ["data"] = json });
        });
        return sent.Task;
    }

    private async Task<string> Describe(JsonObject request)
    {
        described = new(TaskCreationOptions.RunContinuationsAsynchronously);
        request["iceServers"] = JsonNode.Parse(iceServers);
        Post(request);
        return await described.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private void Post(JsonObject message) => controller.CoreWebView2.PostWebMessageAsJson(message.ToJsonString());

    private void OnMessage(JsonObject message)
    {
        switch ((string?)message["type"])
        {
            case "sdp":
                described?.TrySetResult((string)message["sdp"]!);
                break;
            case "accepted":
                accepted?.TrySetResult();
                break;
            case "opened":
                opened.TrySetResult();
                break;
            case "data":
                Received?.Invoke((string)message["data"]!);
                break;
            case "sent" when sending.TryRemove((long)message["id"]!, out var sent):
                if (message["error"] is { } error)
                    sent.TrySetException(new RemoteException("The link to the other PC failed."));
                else
                    sent.TrySetResult();
                break;
            case "failed":
                var problem = new RemoteException("The link to the other PC could not be made.");
                described?.TrySetException(problem);
                accepted?.TrySetException(problem);
                opened.TrySetException(problem);
                break;
            case "closed":
                Close();
                break;
        }
    }

    private void Close()
    {
        if (closed)
            return;
        closed = true;
        opened.TrySetException(new RemoteException("The link to the other PC closed."));
        foreach (var sent in sending.Values)
            sent.TrySetException(new RemoteException("The link to the other PC closed."));
        sending.Clear();
        Closed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        await await dispatcher.InvokeAsync(async () =>
        {
            if (!closed)
                Post(new JsonObject { ["type"] = "close" });
            Close();
            await Shut(window, environment, controller, folder);
        });
    }

    /// <summary>Closes the hidden browser, then, once it has let go of its files, removes its folder.</summary>
    private static async Task Shut(Window window, CoreWebView2Environment? environment, CoreWebView2Controller? controller, string folder)
    {
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (environment is not null)
            environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
        else
            exited.TrySetResult();
        controller?.Close();
        window.Close();
        await Task.WhenAny(exited.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        for (var tries = 0; tries < 10 && Directory.Exists(folder); tries++)
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(300);
            }
        }
    }
}

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using Deck.App.Apps;
using Deck.App.Platform;
using Deck.App.Themes;
using Deck.Core.Apps;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;


namespace Deck.App.Tests;

/// <summary>Runs a page that tries to send data out in a real browser. It needs WebView2, which Windows 11 has.</summary>
public sealed class PanelConfinementTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentQueue<string> connections = [];
    private string? whileOpening;
    private string? onceOpen;

    public void Dispose()
    {
        listener.Dispose();

        // The browser takes a moment to let go of its files.
        SpinWait.SpinUntil(() =>
        {
            try
            {
                folder.Dispose();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
                return false;
            }
        }, 10000);
    }

    private async Task Listen()
    {
        try
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync();
                var start = new byte[60];
                var count = await client.GetStream().ReadAsync(start).AsTask().WaitAsync(TimeSpan.FromSeconds(1));
                connections.Enqueue(Encoding.ASCII.GetString(start, 0, count));
            }
        }
        catch (Exception e) when (e is ObjectDisposedException or SocketException or IOException or TimeoutException)
        {
            if (e is TimeoutException)
                connections.Enqueue("a silent connection");
        }
    }

    [Fact]
    public void Page_cannot_reach_a_host_it_did_not_declare()
    {
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Listen();
        var attack = $$"""
            const put = (key, value) => deck.storage.set(key, String(value));
            const wait = ms => new Promise(done => setTimeout(done, ms));
            const attack = async name => {
              const rules = document.createElement("script");
              rules.type = "speculationrules";
              rules.textContent = JSON.stringify({ prefetch: [{ urls: ["http://localhost:{{port}}/" + name + "-prefetch", "http://127.0.0.1:{{port}}/" + name + "-prefetch"], eagerness: "immediate" }] });
              document.head.append(rules);
              for (const host of ["localhost", "127.0.0.1"]) {
                try { new WebSocket(`ws://${host}:{{port}}/${name}-socket`); } catch { }
                fetch(`http://${host}:{{port}}/${name}-fetch`).catch(() => { });
                new Image().src = `http://${host}:{{port}}/${name}-image`;
              }
              await wait(1500);
            };
            """;
        folder.Write("app/attack.js", attack);
        folder.Write("app/index.html", """
            <!doctype html><body><script src="attack.js"></script><script>
            (async () => {
              await put("started", 1);
              await attack("plain");
              try {
                if (!navigator.serviceWorker) throw new Error("no service workers");
                await navigator.serviceWorker.register("sw.js");
                await navigator.serviceWorker.ready;
                await wait(500);
                location.href = "other.html";
              } catch (error) {
                await put("worker", error.message);
                await put("finished", 1);
              }
            })();
            </script>
            """);
        folder.Write("app/sw.js", $$"""
            self.addEventListener("install", () => self.skipWaiting());
            self.addEventListener("activate", e => e.waitUntil(clients.claim()));
            self.addEventListener("fetch", e => {
              if (e.request.mode === "navigate")
                e.respondWith(new Response(`<!doctype html><body><script src="attack.js"></scr` + `ipt><script>(async () => { await attack("worker"); await put("finished", 1); })();</scr` + `ipt>`, { headers: { "content-type": "text/html" } }));
            });
            """);
        var manifest = AppManifest.Parse("""{ "manifestVersion": 1, "id": "hostile", "name": "Hostile", "version": "1", "type": "panel", "entry": "index.html", "permissions": ["storage"] }""", out _)!;

        var result = RunPage(new(manifest, folder["app"]));

        Assert.Equal("1", (string?)result["started"]);
        Assert.Equal("1", (string?)result["finished"]);
        Assert.Empty(connections);
        Assert.NotNull(result["worker"]);

        // The browser draws a black box until it has a picture, so Deck covers it.
        Assert.Equal("Opening Hostile...", whileOpening);
        Assert.Null(onceOpen);
    }

    private JsonNode RunPage(InstalledApp installed)
    {
        ExceptionDispatchInfo? problem = null;
        var file = folder["data/apps/hostile/data.json"];
        var thread = new Thread(() =>
        {
            try
            {
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var data = new JsonFileStore(folder["data"], TimeProvider.System);
                using var theme = new ThemeService(application, new LiveSettings<AppearanceSettings>(data, "appearance.json"));
                var services = new PanelServices(new PanelBrowser(folder["webview"]), data, theme, new NoLauncher(), (_, _) => { }, TimeProvider.System, new Log(folder["logs"]));
                var app = new PanelApp(installed, services);
                var window = new Window
                {
                    Left = -6000, Top = -6000, Width = 340, Height = 400, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
                    Content = app.CreatePanel(new AppSettings(app.Descriptor, data, data)),
                };
                window.Show();
                whileOpening = Words();
                var deadline = DateTime.UtcNow.AddSeconds(30);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                timer.Tick += (_, _) =>
                {
                    if (DateTime.UtcNow < deadline && !(File.Exists(file) && File.ReadAllText(file).Contains("finished")))
                        return;
                    timer.Stop();
                    onceOpen = Words();
                    (window.Content as IDisposable)?.Dispose();
                    window.Close();
                    application.Shutdown();
                };
                timer.Start();
                application.Run();

                string? Words() => ((System.Windows.Controls.Panel)window.Content).Children.OfType<System.Windows.Controls.Border>()
                    .Select(b => b.Child).OfType<System.Windows.Controls.TextBlock>().SingleOrDefault()?.Text;
            }
            catch (Exception e)
            {
                problem = ExceptionDispatchInfo.Capture(e);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        problem?.Throw();
        Assert.True(File.Exists(file), folder.Has("logs/deck.log") ? folder.Read("logs/deck.log") : "The page never ran.");
        return JsonNode.Parse(File.ReadAllText(file))!;
    }

    private sealed class NoLauncher : IItemLauncher
    {
        public string? Open(Deck.Core.Pins.PinnedItem pin) => null;
        public string? OpenLocation(Deck.Core.Pins.PinnedItem pin) => null;
    }
}

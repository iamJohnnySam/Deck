using System.Security.Cryptography;
using System.Text;
using Deck.Core.Apps;
using Microsoft.Web.WebView2.Core;

namespace Deck.App.Apps;

/// <summary>
/// The browsers that panel apps' pages run in. Apps that declared the same hosts share one, and that browser can find no other
/// host. So whatever a page tries, including things the page's own policy does not cover, it cannot reach more than it declared.
/// </summary>
public sealed class PanelBrowser(string dataFolder)
{
    private readonly Dictionary<string, Task<CoreWebView2Environment>> running = [];

    public Task<CoreWebView2Environment> GetAsync(AppManifest app)
    {
        var hosts = Hosts(app);
        if (!running.TryGetValue(hosts, out var environment) || environment.IsFaulted || environment.IsCanceled)
        {
            // One folder can only be used with one set of options at a time.
            var folder = Path.Combine(dataFolder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hosts)))[..16]);
            running[hosts] = environment = CoreWebView2Environment.CreateAsync(null, folder, new(Arguments(app)));
        }

        return environment;
    }

    /// <summary>Call after the browser itself has stopped, so the next app starts a new one.</summary>
    public void Forget(AppManifest app) => running.Remove(Hosts(app));

    private static string Hosts(AppManifest app) => string.Join(' ', app.Network.Order(StringComparer.Ordinal));

    /// <summary>A proxy would look hosts up itself and so go around the rules, which is why none is used.</summary>
    private static string Arguments(AppManifest app)
    {
        var rules = string.Join(" , ", app.Network.Select(h => $"EXCLUDE {h}").Prepend("MAP * ~NOTFOUND"));
        return $"--host-resolver-rules=\"{rules}\" --no-proxy-server --force-webrtc-ip-handling-policy=disable_non_proxied_udp "
            + "--autoplay-policy=no-user-gesture-required";
    }
}

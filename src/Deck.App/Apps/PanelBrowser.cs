using Microsoft.Web.WebView2.Core;

namespace Deck.App.Apps;

/// <summary>The one browser that every panel app's page runs in. It starts when the first app opens.</summary>
public sealed class PanelBrowser(string dataFolder)
{
    private Task<CoreWebView2Environment>? environment;

    public Task<CoreWebView2Environment> GetAsync()
    {
        if (environment is null || environment.IsFaulted || environment.IsCanceled)
            environment = CoreWebView2Environment.CreateAsync(null, dataFolder);
        return environment;
    }

    /// <summary>Call after the browser itself has stopped, so the next app starts a new one.</summary>
    public void Forget() => environment = null;
}

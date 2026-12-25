using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Deck.App.Platform;
using Deck.App.Themes;
using Deck.Core.Apps;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Deck.App.Apps;

/// <summary>Shows a panel app's page, kept inside its own box, or explains why it cannot.</summary>
public sealed class PanelView : Grid, IDisposable
{
    private static readonly string Script = ReadScript();
    private readonly InstalledApp app;
    private readonly PanelBridge bridge;
    private readonly AppSettings settings;
    private readonly PanelBrowser browser;
    private readonly ThemeService theme;
    private readonly Log log;
    private readonly List<string> waiting = [];
    private WebView2CompositionControl? web;
    private Border? cover;
    private bool pageReady;
    private bool disposed;

    public PanelView(InstalledApp app, PanelBridge bridge, AppSettings settings, PanelBrowser browser, ThemeService theme, Log log)
    {
        (this.app, this.bridge, this.settings, this.browser, this.theme, this.log) = (app, bridge, settings, browser, theme, log);
        settings.Changed += OnSettingChanged;
        theme.Applied += OnThemeChanged;
        Loaded += OnFirstShown;
    }

    /// <summary>Tells the page that the user chose one of the app's menu options.</summary>
    public void SendAction(string id)
    {
        if (pageReady)
            Send(PanelBridge.Action(id));
        else
            waiting.Add(PanelBridge.Action(id));
    }

    public void Dispose()
    {
        disposed = true;
        settings.Changed -= OnSettingChanged;
        theme.Applied -= OnThemeChanged;
        Loaded -= OnFirstShown;
        StopPage();
    }

    private static string ReadScript()
    {
        using var stream = typeof(PanelView).Assembly.GetManifestResourceStream("deck-bridge.js")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private void OnFirstShown(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstShown;
        StartPage();
    }

    private async void StartPage()
    {
        StopPage();
        var view = web = new WebView2CompositionControl { DefaultBackgroundColor = PanelColour() };
        Children.Add(view);
        Children.Add(cover = Cover());
        try
        {
            var environment = await browser.GetAsync(app.Manifest);
            if (view != web)
                return;
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.ProfileName = app.Manifest.Id;

            // Only deck.storage lasts, so removing an app or its data leaves nothing in the browser.
            options.IsInPrivateModeEnabled = true;
            await view.EnsureCoreWebView2Async(environment, options);
            if (view != web)
                return;
            await Confine(view.CoreWebView2, environment);
            if (view == web)
                view.CoreWebView2.Navigate($"{ContentPolicy.Origin(app.Manifest.Id)}/{app.Manifest.Entry.Replace('\\', '/')}");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Explain("This app needs Microsoft Edge WebView2, which is not on this PC. Install it from Microsoft's website, then try again.");
        }
        catch (Exception e)
        {
            log.Error($"{app.Manifest.Id} could not start", e);
            if (view == web)
                Explain($"{app.Manifest.Name} could not start: {e.Message}");
        }
    }

    /// <summary>Hides the page while it opens. Until then the browser draws nothing, or a black box.</summary>
    private Border Cover()
    {
        var text = new TextBlock { Text = $"Opening {app.Manifest.Name}...", TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var over = new Border { Child = text };
        over.SetResourceReference(Border.BackgroundProperty, "Panel");
        return over;
    }

    private async void UncoverSoon()
    {
        if (cover is not { } over)
            return;
        cover = null;

        // The page is ready a little before its first picture is, and nothing says when that comes.
        await Task.Delay(200);
        Children.Remove(over);
    }

    private void StopPage()
    {
        pageReady = false;
        Children.Clear();
        var old = web;
        (web, cover) = (null, null);
        old?.Dispose();
    }

    /// <summary>Keeps the page to its own files, the hosts it declared and the bridge.</summary>
    private async Task Confine(CoreWebView2 core, CoreWebView2Environment environment)
    {
        var options = core.Settings;
        options.AreDevToolsEnabled = false;
        options.AreHostObjectsAllowed = false;
        options.AreDefaultContextMenusEnabled = false;
        options.AreDefaultScriptDialogsEnabled = false;
        options.AreBrowserAcceleratorKeysEnabled = false;
        options.IsStatusBarEnabled = false;
        options.IsZoomControlEnabled = false;
        options.IsPasswordAutosaveEnabled = false;
        options.IsGeneralAutofillEnabled = false;

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) => Answer(e, environment);
        core.NavigationStarting += (_, e) => e.Cancel = !IsOwn(e.Uri);
        core.FrameNavigationStarting += (_, e) => e.Cancel = !IsOwn(e.Uri);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) =>
        {
            e.State = CoreWebView2PermissionState.Deny;
            e.Handled = true;
        };
        core.WebMessageReceived += OnMessage;
        core.DOMContentLoaded += (_, _) =>
        {
            pageReady = true;
            foreach (var message in waiting)
                Send(message);
            waiting.Clear();
        };
        core.NavigationCompleted += (_, _) => UncoverSoon();
        core.ProcessFailed += OnProcessFailed;
        await core.AddScriptToExecuteOnDocumentCreatedAsync(Script);
    }

    private bool IsOwn(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && ContentPolicy.IsOwn(uri, app.Manifest);

    private void Answer(CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Environment environment)
    {
        var known = Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri);

        // A service worker could answer in place of Deck and leave the page without its content policy.
        if (!known || !ContentPolicy.IsAllowed(uri!, app.Manifest) || e.Request.Headers.Contains("Service-Worker"))
        {
            e.Response = environment.CreateWebResourceResponse(null, 403, "Not allowed", "");
            return;
        }

        if (!ContentPolicy.IsOwn(uri!, app.Manifest))
            return;

        // Read whole, so an open file never blocks an update of the app.
        var file = ContentPolicy.FileFor(uri!, app);
        try
        {
            e.Response = file is null
                ? environment.CreateWebResourceResponse(null, 404, "Not found", "")
                : environment.CreateWebResourceResponse(new MemoryStream(File.ReadAllBytes(file)), 200, "OK",
                    $"Content-Type: {ContentPolicy.TypeOf(file)}\r\nContent-Security-Policy: {ContentPolicy.Header(app.Manifest)}\r\n"
                    + "X-Content-Type-Options: nosniff\r\nX-DNS-Prefetch-Control: off\r\nReferrer-Policy: no-referrer\r\nCache-Control: no-store");
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            e.Response = environment.CreateWebResourceResponse(null, 500, "Not readable", "");
        }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsOwn(e.Source))
            return;
        string message;
        try
        {
            message = e.TryGetWebMessageAsString();
        }
        catch (ArgumentException)
        {
            return;
        }

        Send(bridge.Handle(message));
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        var browserStopped = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
        if (!browserStopped && e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive))
            return;
        log.Error($"{app.Manifest.Id} stopped: {e.ProcessFailedKind}");
        if (browserStopped)
            browser.Forget(app.Manifest);

        // The page cannot be taken down from inside its own event.
        Dispatcher.BeginInvoke(() => Explain($"{app.Manifest.Name} stopped working."));
    }

    private void Explain(string problem)
    {
        if (disposed)
            return;
        StopPage();
        var text = new TextBlock { Text = problem, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 12) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var again = new Button { Content = "Try again", HorizontalAlignment = HorizontalAlignment.Left };
        again.Click += (_, _) => StartPage();
        Children.Add(new StackPanel { Children = { text, again } });
    }

    private void OnSettingChanged(string key) => Tell(() => bridge.SettingChanged(key));

    private void OnThemeChanged()
    {
        if (web is not null)
            web.DefaultBackgroundColor = PanelColour();
        Tell(bridge.ThemeChanged);
    }

    private void Tell(Func<string> message)
    {
        // A page that is still loading asks for the current values itself.
        if (pageReady)
            Send(message());
    }

    private void Send(string json) => web?.CoreWebView2?.PostWebMessageAsJson(json);

    private static System.Drawing.Color PanelColour() =>
        Application.Current.Resources["Panel"] is SolidColorBrush { Color: var c } ? System.Drawing.Color.FromArgb(c.R, c.G, c.B) : System.Drawing.Color.White;
}

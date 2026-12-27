using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace DeckViewer;

static class Program
{
    public static readonly string Local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeckViewer");

    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Directory.CreateDirectory(Local);
        string? file = null;
        var pick = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] != "--deck-action")
            {
                file = Path.GetFullPath(args[i]);
                continue;
            }
            switch (i + 1 < args.Length ? args[++i] : "")
            {
                case "register":
                    FileTypes.Register();
                    MessageBox.Show("CAD Viewer is now in the \"Open with\" list for STEP, IGES, STL, OBJ, 3MF, glTF and DXF files.\n\nTo make it the one that opens them on a double-click, right-click such a file, choose Open with > Choose another app, pick CAD Viewer and tick \"Always\".", "CAD Viewer");
                    return;
                case "unregister":
                    FileTypes.Unregister();
                    MessageBox.Show("CAD Viewer is no longer offered for CAD files.", "CAD Viewer");
                    return;
                case "open":
                    pick = true;
                    break;
            }
        }
        FileTypes.RefreshIfMoved();
        Application.Run(new ViewerForm(DeckEnv.Load(), file, pick));
    }
}

/// <summary>What Deck tells the app when it starts it. Saved, so a copy opened from Explorer looks and behaves the same.</summary>
sealed record DeckEnv(string? SettingsFile, string Theme, string Accent)
{
    static readonly string Saved = Path.Combine(Program.Local, "deck.json");

    public static DeckEnv Load()
    {
        var settings = Environment.GetEnvironmentVariable("DECK_SETTINGS_FILE");
        if (settings is not null)
        {
            var env = new DeckEnv(settings, Environment.GetEnvironmentVariable("DECK_THEME") ?? "light", Environment.GetEnvironmentVariable("DECK_ACCENT") ?? "#1583B5");
            try { File.WriteAllText(Saved, JsonSerializer.Serialize(env)); } catch (IOException) { }
            return env;
        }
        try { return JsonSerializer.Deserialize<DeckEnv>(File.ReadAllText(Saved)) ?? Default; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return Default; }
    }

    static DeckEnv Default => new(null, "light", "#1583B5");
}

sealed class ViewerForm : Form
{
    const string Origin = "https://viewer.local/";
    static readonly string WebFolder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "web")) + Path.DirectorySeparatorChar;
    static readonly string FontFolder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

    readonly WebView2 web = new() { Dock = DockStyle.Fill };
    readonly Dictionary<string, string> served = [];
    readonly DeckEnv env;
    readonly bool pick;
    string? startFile;
    FileSystemWatcher? watcher;

    public ViewerForm(DeckEnv env, string? file, bool pick)
    {
        this.env = env;
        startFile = file;
        this.pick = pick;
        Text = "CAD Viewer";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        Size = new Size(1280, 820);
        MinimumSize = new Size(640, 420);
        BackColor = env.Theme == "dark" ? Color.FromArgb(30, 30, 30) : Color.White;
        web.DefaultBackgroundColor = BackColor;
        Controls.Add(web);
        Load += async (_, _) => await Start();
        FormClosed += (_, _) => watcher?.Dispose();
    }

    async Task Start()
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Program.Local, "WebView2"));
            await web.EnsureCoreWebView2Async(environment);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("CAD Viewer needs Microsoft Edge WebView2, which is missing from this PC.\n\nGet it free from https://go.microsoft.com/fwlink/p/?LinkId=2124703 and start CAD Viewer again.", "CAD Viewer");
            Close();
            return;
        }

        var core = web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = Environment.GetEnvironmentVariable("DECKVIEWER_DEVTOOLS") == "1";
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += Serve;
        core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Origin, StringComparison.Ordinal);
        core.FrameNavigationStarting += (_, e) => e.Cancel = !(e.Uri.StartsWith(Origin, StringComparison.Ordinal) || e.Uri == "about:blank");
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.WebMessageReceived += OnMessage;
        core.Navigate(Origin + "index.html");
        WatchSettings();
    }

    /// <summary>Everything the page loads comes from here: its own files, the files the user opened, and Windows' fonts for DXF text.</summary>
    void Serve(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var path = Uri.UnescapeDataString(new Uri(e.Request.Uri).AbsolutePath.TrimStart('/'));
        string? file = null;
        if (path.StartsWith("__open/", StringComparison.Ordinal))
        {
            // __open/<id>/<name> is the file itself; anything else under it is a file beside it, such as a glTF's .bin.
            var bits = path.Split('/', 3);
            if (bits.Length == 3 && served.TryGetValue(bits[1], out var opened))
            {
                var folder = Path.GetDirectoryName(opened)! + Path.DirectorySeparatorChar;
                var beside = Path.GetFullPath(Path.Combine(folder, bits[2]));
                file = beside.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? beside : null;
            }
        }
        else if (path.StartsWith("__fonts/", StringComparison.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (name.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
                file = Path.Combine(FontFolder, name);
        }
        else
        {
            var full = Path.GetFullPath(Path.Combine(WebFolder, path));
            if (full.StartsWith(WebFolder, StringComparison.OrdinalIgnoreCase))
                file = full;
        }

        var factory = web.CoreWebView2.Environment;
        if (file is null || !File.Exists(file))
        {
            e.Response = factory.CreateWebResourceResponse(null, 404, "Not Found", "");
            return;
        }
        try
        {
            var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            e.Response = factory.CreateWebResourceResponse(stream, 200, "OK", $"Content-Type: {ContentType(file)}\nCache-Control: no-cache");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            e.Response = factory.CreateWebResourceResponse(null, 403, "Forbidden", "");
        }
    }

    static string ContentType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".wasm" => "application/wasm",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".json" => "application/json",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream",
    };

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        var message = JsonNode.Parse(e.WebMessageAsJson);
        switch ((string?)message?["type"])
        {
            case "ready":
                Post(new { type = "init", settings = ReadSettings(), theme = env.Theme, accent = env.Accent });
                if (startFile is not null)
                    Open(startFile);
                else if (pick)
                    Pick();
                startFile = null;
                break;
            case "pick":
                Pick();
                break;
            case "open":
                Open((string)message!["path"]!);
                break;
            case "dropped":
                if (e.AdditionalObjects.OfType<CoreWebView2File>().FirstOrDefault() is { } dropped)
                    Open(dropped.Path);
                break;
            case "title":
                Text = (string?)message!["text"] ?? "CAD Viewer";
                break;
            case "saveImage":
                SaveImage((string)message!["data"]!, (string?)message["name"] ?? "view.png");
                break;
        }
    }

    void Pick()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Open a file",
            Filter = "Files Viewer opens|*.step;*.stp;*.igs;*.iges;*.brep;*.stl;*.obj;*.3mf;*.glb;*.gltf;*.dxf;*.pdf|3D models|*.step;*.stp;*.igs;*.iges;*.brep;*.stl;*.obj;*.3mf;*.glb;*.gltf|Drawings|*.dxf;*.pdf|All files|*.*",
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            Open(dialog.FileName);
    }

    void Open(string path)
    {
        if (!File.Exists(path))
        {
            Post(new { type = "error", message = $"{Path.GetFileName(path)} is not there any more." });
            return;
        }
        var id = Guid.NewGuid().ToString("N");
        served[id] = path;
        var name = Path.GetFileName(path);
        Post(new { type = "file", url = $"{Origin}__open/{id}/{Uri.EscapeDataString(name)}", path, name, size = new FileInfo(path).Length });
    }

    void SaveImage(string dataUrl, string name)
    {
        using var dialog = new SaveFileDialog { Title = "Save picture", FileName = name, Filter = "PNG picture|*.png" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            File.WriteAllBytes(dialog.FileName, Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',') + 1)..]));
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            Post(new { type = "error", message = $"The picture could not be saved: {x.Message}" });
        }
    }

    JsonNode ReadSettings()
    {
        try { return env.SettingsFile is null ? new JsonObject() : JsonNode.Parse(File.ReadAllText(env.SettingsFile)) ?? new JsonObject(); }
        catch (Exception x) when (x is IOException or JsonException or UnauthorizedAccessException) { return new JsonObject(); }
    }

    /// <summary>Deck rewrites the settings file when the user changes a setting, so the open window follows.</summary>
    void WatchSettings()
    {
        if (env.SettingsFile is null || Path.GetDirectoryName(env.SettingsFile) is not { } folder || !Directory.Exists(folder))
            return;
        watcher = new FileSystemWatcher(folder, Path.GetFileName(env.SettingsFile)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
        FileSystemEventHandler changed = (_, _) => BeginInvoke(() => Post(new { type = "settings", settings = ReadSettings() }));
        watcher.Changed += changed;
        watcher.Created += changed;
        watcher.Renamed += (s, e) => changed(s, e);
        watcher.EnableRaisingEvents = true;
    }

    void Post(object message) => web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message));
}

/// <summary>Puts Viewer in Explorer's "Open with" list. Windows leaves the choice of default to the user.</summary>
static class FileTypes
{
    const string ProgId = "DeckViewer.CadFile";
    static readonly string[] Extensions = [".step", ".stp", ".igs", ".iges", ".brep", ".stl", ".obj", ".3mf", ".glb", ".gltf", ".dxf"];

    public static void Register()
    {
        var exe = Environment.ProcessPath!;
        using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}"))
        {
            key.SetValue("", "CAD file");
            using (var icon = key.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
            using (var open = key.CreateSubKey(@"shell\open")) open.SetValue("FriendlyAppName", "CAD Viewer");
            using var command = key.CreateSubKey(@"shell\open\command");
            command.SetValue("", $"\"{exe}\" \"%1\"");
        }
        foreach (var extension in Extensions)
        {
            using var list = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{extension}\OpenWithProgids");
            list.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        Changed();
    }

    public static void Unregister()
    {
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{ProgId}", false);
        foreach (var extension in Extensions)
        {
            using var list = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{extension}\OpenWithProgids", true);
            list?.DeleteValue(ProgId, false);
        }
        Changed();
    }

    /// <summary>An update can put Viewer in a new folder. Follow it, so double-clicking a file keeps working.</summary>
    public static void RefreshIfMoved()
    {
        using var command = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ProgId}\shell\open\command");
        if (command?.GetValue("") is string registered && !registered.StartsWith($"\"{Environment.ProcessPath}\"", StringComparison.OrdinalIgnoreCase))
            Register();
    }

    static void Changed() => SHChangeNotify(0x08000000, 0, 0, 0);

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, int flags, nint item1, nint item2);
}

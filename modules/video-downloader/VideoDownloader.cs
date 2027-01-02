using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.App;
using Deck.App.Tools;
using Deck.Core.Apps;

namespace Deck.Modules.VideoDownloader;

/// <summary>Downloads videos from links, which are typed in its panel or sent by its add-on in Edge.</summary>
public sealed partial class VideoDownloader : ObservableObject, IDeckApp, IRunningApp
{
    /// <summary>A download that has no folder yet.</summary>
    private sealed record Waiting(VideoSource Source, string Quality, bool? Whole, int Count);

    private readonly AppSettings settings;
    private readonly AppCatalog catalog;
    private readonly YtDlpInstaller installer;
    private readonly EdgeAddOn addOn;
    private readonly BrowserLink browser;
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private readonly Queue<Waiting> toPlace = new();
    private bool isPlacing;

    /// <summary>The folder that was already chosen for what Detect found, when it took over from a download.</summary>
    private string? chosenFolder;

    public VideoDownloader(AppDescriptor descriptor, DeckPaths paths, AppCatalog catalog, ToolServices services)
    {
        Descriptor = descriptor with { Icon = "\uE896" };
        this.catalog = catalog;
        settings = services.Settings(Descriptor);
        var root = Path.Combine(paths.Root, "video-downloader");
        installer = new(new HttpClient { Timeout = TimeSpan.FromMinutes(10) }, root);
        addOn = new(root);
        var tool = new YtDlp(installer.Program);
        static Helpers Helpers() => new(YtDlp.Find("ffmpeg.exe"), YtDlp.Find("node.exe"));
        Detection = new(new StreamBrowser(root), tool, Helpers, Path.Combine(root, "unfinished"), Qualities, () => Quality);
        Queue = new(tool, Helpers, root, action => ui.BeginInvoke(action));
        Queue.Load();
        Queue.Changed += () =>
        {
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(IsEmpty));
        };
        Queue.SavedPrivately += () => Notice = "The incognito download was saved. Nothing about it is kept here.";
        Queue.NeedsBrowser += DetectInstead;
        browser = new(addOn.Key(), source => Download(source), Greeted);
        addOn.Refresh(BrowserLink.UsualPort);
        settings.Changed += _ => OnPropertyChanged(nameof(Quality));
        catalog.Changed += Follow;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Queue.StopAll();
    }

    public AppDescriptor Descriptor { get; }
    public DownloadQueue Queue { get; }
    public Detection Detection { get; }

    /// <summary>The folder from Settings, or Downloads. Each download starts from it when Deck asks where to save.</summary>
    public string Folder => settings.Get<string>("folder") is { Length: > 0 } chosen
        ? chosen : FolderChoice.Downloads;

    public IReadOnlyList<string> Qualities => Descriptor.Settings.Single(s => s.Key == "quality").Choices!;

    /// <summary>The quality of the next download, here and from Edge.</summary>
    public string Quality
    {
        get => settings.Get<string>("quality");
        set => settings.TrySet("quality", SettingDefinition.Json(value), out _);
    }

    public bool IsRunning => Queue.IsBusy;
    public bool IsEmpty => Queue.Items.Count == 0;
    public bool NeedsYtDlp => !installer.IsInstalled;
    public bool NeedsFfmpeg => YtDlp.Find("ffmpeg.exe") is null;
    public bool NeedsEdge => !addOn.WasConnected;
    public string AddOnFolder => addOn.Folder;

    [ObservableProperty]
    public partial string Link { get; set; } = "";

    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    /// <summary>True when the links typed here are downloaded incognito. Off again after a restart.</summary>
    [ObservableProperty]
    public partial bool IsIncognito { get; set; }

    /// <summary>Good news that no line in the list tells.</summary>
    [ObservableProperty]
    public partial string Notice { get; private set; } = "";

    /// <summary>What getting yt-dlp is doing, or how it ended.</summary>
    [ObservableProperty]
    public partial string ToolStatus { get; private set; } = "";

    /// <summary>True while the steps for the Edge button are shown.</summary>
    [ObservableProperty]
    public partial bool ShowsSteps { get; private set; }

    /// <summary>Why the Edge button cannot reach Deck.</summary>
    [ObservableProperty]
    public partial string BrowserProblem { get; private set; } = "";

    public object CreatePanel(AppSettings settings) => VideoPanel.Create(this);

    public void Invoke(string actionId)
    {
        switch (actionId)
        {
            case "folder":
                Directory.CreateDirectory(Folder);
                OpenFolder(Folder);
                break;
            case "browser":
                SetUpEdge();
                break;
            case "update":
                GetYtDlpCommand.Execute(null);
                break;
        }
    }

    /// <summary>Starts a download. Returns why it could not, in words for the user.</summary>
    private string? Download(VideoSource source)
    {
        if (NotReady is { } missing)
            return missing;
        Notice = "";
        Enqueue(new(source, Quality, null, 1));
        return null;
    }

    private void Enqueue(Waiting next)
    {
        toPlace.Enqueue(next);
        // Later, so that Edge has its answer before the question is on screen.
        ui.BeginInvoke(Place);
    }

    /// <summary>What is missing before anything can be downloaded, in words for the user.</summary>
    private string? NotReady
    {
        get
        {
            if (NeedsYtDlp)
                return "Open the Video downloader in Deck first, to get yt-dlp.";
            if (NeedsFfmpeg)
                return "FFmpeg is not on this PC. The Video downloader in Deck says how to get it.";
            return null;
        }
    }

    /// <summary>Asks where each waiting download goes, one question at a time, and starts it. No folder means no download.</summary>
    private void Place()
    {
        if (isPlacing)
            return;
        isPlacing = true;
        try
        {
            while (toPlace.TryDequeue(out var next))
            {
                if ((settings.Get<bool>("ask") ? FolderChoice.Ask(next.Source, Folder) : Folder) is { } folder)
                    Queue.Add(next.Source, next.Quality, folder, next.Whole, next.Count);
            }
        }
        finally
        {
            isPlacing = false;
        }
    }

    /// <summary>Call when the panel is shown, as FFmpeg may have been installed since.</summary>
    public void Look()
    {
        foreach (var name in new[] { nameof(NeedsYtDlp), nameof(NeedsFfmpeg), nameof(NeedsEdge) })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void DownloadLink()
    {
        if (VideoLink.Read(Link) is not { } link)
        {
            Problem = "Paste the address of a page with a video.";
            return;
        }

        Problem = Download(new(link, IsPrivate: IsIncognito)) ?? "";
        if (Problem.Length == 0)
            Link = "";
    }

    /// <summary>Finds the videos behind the link, to choose one with its quality and name.</summary>
    [RelayCommand]
    private async Task DetectAsync()
    {
        Problem = VideoLink.Read(Link) is null ? "Paste the address of a page with a video." : NotReady ?? "";
        if (Problem.Length > 0 || Detection.IsBusy)
            return;
        (chosenFolder, Notice) = (null, "");
        await Detection.DetectAsync(VideoLink.Read(Link)!, IsIncognito);
    }

    /// <summary>A browser may be let in where yt-dlp was not. What it finds takes the place of the failed download, which stays when it finds nothing.</summary>
    private async void DetectInstead(DownloadItem item)
    {
        // Something that waits for the user's choice is not replaced.
        if (Detection.IsBusy || Detection.HasFound)
            return;
        (chosenFolder, Notice, item.Detail) = (null, "", "That did not work, so Deck is detecting it instead");
        await Detection.DetectAsync(item.Source.Link, item.IsPrivate);
        if (!Detection.HasFound)
        {
            if (!item.IsActive)
                item.Detail = "No video was found, not even by playing the page. If it needs a click first, paste the link, choose Detect, then Show the page.";
            return;
        }

        chosenFolder = item.Folder;
        Notice = $"The direct download did not work, so Deck detected the video. Choose a quality below. It goes to {item.Folder}.";
        if (!item.IsActive)
            Queue.Remove(item);
    }

    [RelayCommand]
    private void DownloadFound()
    {
        if (Detection.Chosen is not { } chosen)
            return;
        Problem = NotReady ?? "";
        if (Problem.Length > 0)
            return;
        (Notice, Link) = ("", "");
        if (chosenFolder is { } folder)
            Queue.Add(chosen.Source, chosen.Quality, folder, chosen.Video.IsWhole, chosen.Video.Count);
        else
            Enqueue(new(chosen.Source, chosen.Quality, chosen.Video.IsWhole, chosen.Video.Count));
        chosenFolder = null;
        Detection.Clear();
    }

    [RelayCommand]
    private async Task GetYtDlpAsync()
    {
        if (IsRunning)
        {
            ToolStatus = "Wait for the downloads to finish, then update yt-dlp.";
            return;
        }

        try
        {
            ToolStatus = "Getting yt-dlp";
            await installer.InstallAsync(new Progress<double>(p =>
            {
                if (GetYtDlpCommand.IsRunning)
                    ToolStatus = $"Getting yt-dlp, {p:P0}";
            }));
            ToolStatus = $"yt-dlp {FileVersionInfo.GetVersionInfo(installer.Program).ProductVersion?.Split(' ')[0]} is ready.";
        }
        catch (Exception e) when (e is DownloadException or HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            ToolStatus = e is DownloadException ? e.Message : $"yt-dlp could not be downloaded. ({e.Message})";
        }

        Look();
    }

    [RelayCommand]
    private void SetUpEdge()
    {
        addOn.Write(BrowserLink.UsualPort);
        ShowsSteps = true;
    }

    [RelayCommand]
    private void CopyAddress() => Clipboard.SetDataObject("edge://extensions", true);

    [RelayCommand]
    private void CopyAddOnFolder() => Clipboard.SetDataObject(addOn.Folder, true);

    private void Greeted()
    {
        if (!addOn.WasConnected)
            addOn.RememberConnected();
        ShowsSteps = false;
        OnPropertyChanged(nameof(NeedsEdge));
    }

    /// <summary>Listens for Edge only while this app is in Deck and turned on.</summary>
    private void Follow()
    {
        var isHere = catalog.All.Contains(this);
        if (isHere && catalog.IsOn(Descriptor.Id))
        {
            BrowserProblem = browser.Start() ?? "";
            return;
        }

        browser.Stop();
        toPlace.Clear();
        Detection.CancelCommand.Execute(null);
        Queue.StopAll();
        if (!isHere)
            catalog.Changed -= Follow;
    }

    private static void OpenFolder(string folder)
    {
        using var opened = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }
}

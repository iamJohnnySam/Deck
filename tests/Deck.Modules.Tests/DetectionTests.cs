using Deck.Core.Tests;
using Deck.Modules.VideoDownloader;

namespace Deck.Modules.Tests;

public sealed class DetectionTests : IDisposable
{
    private const string Page = "https://a.example/film";
    private const string Master = "https://cdn.example/master.m3u8?token=1";
    private readonly TempFolder folder = new();
    private readonly FakeBrowser browser = new();
    private readonly FakeTool tool = new();

    public void Dispose() => folder.Dispose();

    private Detection New() => new(browser, tool, () => new(null, null), folder.Path, ["Best", "720p", "480p", "Sound only"], () => "480p");

    [Theory]
    [InlineData("https://a.example/x", "application/vnd.apple.mpegurl; charset=utf-8", 0, true)]
    [InlineData("https://a.example/m.mpd?a=1", "text/plain", 0, true)]
    [InlineData("https://a.example/film", "video/mp4", 5000000, true)]
    [InlineData("https://a.example/blip", "video/mp4", 900, false)]
    [InlineData("https://a.example/1.ts", "video/mp2t", 5000000, false)]
    [InlineData("https://a.example/1.m4s", "video/mp4", 5000000, false)]
    [InlineData("https://a.example/page", "text/html", 5000000, false)]
    [InlineData("blob:https://a.example/1", "video/mp4", 5000000, false)]
    public void Knows_a_video_by_its_kind_or_name(string link, string type, long size, bool isVideo) =>
        Assert.Equal(isVideo, StreamFinder.Find(new(link, 200, type, size, null)) is not null);

    [Fact]
    public void The_size_is_that_of_the_whole_file()
    {
        Assert.Equal(5000, StreamFinder.Size("bytes 0-99/5000", "100"));
        Assert.Equal(100, StreamFinder.Size(null, "100"));
        Assert.Equal(0, StreamFinder.Size("bytes 0-99/*", "100"));
    }

    [Fact]
    public void The_sizes_of_a_stream_are_not_other_videos()
    {
        var sizes = StreamFinder.Children("#EXTM3U\r\n#EXT-X-MEDIA:TYPE=AUDIO,URI=\"a.m3u8\"\r\n#EXT-X-STREAM-INF:BANDWIDTH=1\r\nlow/v.m3u8\r\n", "https://a.example/x/m.m3u8");
        Assert.Equal(["https://a.example/x/low/v.m3u8", "https://a.example/x/a.m3u8"], sizes);
        var list = new CaughtList();
        Assert.True(list.Add(new("https://a.example/x/low/v.m3u8?t=1", true, false, 0, null)));
        list.Hide(sizes);
        Assert.Empty(list.Found);
        Assert.False(list.Add(new("https://a.example/x/a.m3u8?t=2", true, false, 0, null)));
    }

    [Fact]
    public async Task A_stream_is_offered_with_its_qualities_and_asked_for_as_the_page_did()
    {
        browser.Videos = new("The film", "Browser/1", [new(Master, true, false, 0, "https://player.example/")], new Dictionary<string, string> { [Master] = "the cookies" });
        tool.Answer = """{"title":"master","formats":[{"height":720,"width":1280,"vcodec":"avc1","tbr":2200}]}""";
        var detection = New();
        await detection.DetectAsync(Page, false);
        Assert.Equal(["Best", "720p, 2.2 Mb/s", "Sound only"], detection.Selected!.Qualities.Select(q => q.Label));
        Assert.Contains("--referer=https://player.example/", tool.Asked[^1]);
        Assert.Equal("the cookies", tool.Cookies);
        Assert.Empty(Directory.GetFileSystemEntries(folder.Path));

        (detection.Quality, detection.Name) = (detection.Selected.Qualities[1], " Mine ");
        var (source, quality, _) = detection.Chosen!.Value;
        Assert.Equal((Master, "Mine", "the cookies", "720p"), (source.Link, source.Name, source.Cookies, quality));
    }

    [Fact]
    public async Task A_site_that_yt_dlp_knows_is_not_waited_for()
    {
        browser.NeverFinds = true;
        tool.Answer = """{"title":"The clip","extractor_key":"Youtube","formats":[{"height":360,"width":640,"vcodec":"avc1"}]}""";
        var detection = New();
        await detection.DetectAsync(Page, false).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(("1. The clip", "The clip", Page), (detection.Selected!.Label, detection.Name, detection.Selected.Source.Link));
        Assert.Single(tool.Asked);
        Assert.True(browser.WasStopped);
    }

    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=L", 0)]
    [InlineData("https://www.youtube.com/watch?v=b2&list=L", 2)]
    public async Task A_playlist_is_offered_whole_and_by_video(string link, int selected)
    {
        browser.NeverFinds = true;
        tool.Answer = """{"title":"Songs","extractor_key":"YoutubeTab","entries":[{"id":"a1","title":"One","url":"https://www.youtube.com/watch?v=a1"},{"id":"b2","title":"Two","url":"https://www.youtube.com/watch?v=b2"},{"id":"c3","title":"[Private video]","url":"https://www.youtube.com/watch?v=c3"}]}""";
        var detection = New();
        await detection.DetectAsync(link, true);
        Assert.Equal(["Whole playlist: Songs (3 videos)", "1. One", "2. Two"], detection.Found.Select(f => f.Label));
        Assert.Equal((detection.Found[selected], "480p", "Up to 480p", selected > 0), (detection.Selected, detection.Quality!.Name, detection.Quality.Label, detection.HasName));
        detection.Selected = detection.Found[0];
        var (source, _, video) = detection.Chosen!.Value;
        Assert.Equal((link, null, true, 3, true), (source.Link, source.Name, video.IsWhole, video.Count, source.IsPrivate));
        detection.Selected = detection.Found[1];
        (source, _, video) = detection.Chosen!.Value;
        Assert.Equal(("https://www.youtube.com/watch?v=a1", "One", false, true), (source.Link, source.Name, video.IsWhole, source.IsPrivate));
    }

    [Fact]
    public async Task A_stream_address_needs_no_browser()
    {
        tool.Answer = """{"title":"x"}""";
        var detection = New();
        await detection.DetectAsync(Master, false);
        Assert.True(detection.HasFound);
        Assert.Equal(0, browser.Opened);
    }

    [Fact]
    public async Task Says_so_when_there_is_no_video()
    {
        (tool.Code, tool.Error) = (1, "ERROR: Unsupported URL: " + Page);
        var detection = New();
        await detection.DetectAsync(Page, true);
        Assert.Equal((false, false, "No video was found. If the page needs a click to play, detect again and choose Show the page."), (detection.HasFound, detection.IsBusy, detection.Status));
        Assert.Contains("Unsupported URL", detection.Log, StringComparison.Ordinal);
        Assert.Contains("--no-cache-dir", tool.Asked[0]);
    }

    [Fact]
    public void Cookies_are_written_as_yt_dlp_reads_them()
    {
        var text = CookieFile.Write([new(".a.example", "/", "n", "v", true, DateTime.UnixEpoch.AddSeconds(5)), new("b.example", "/p", "m", "w", false, null), new("c", "/", "bad", "x\ny", false, null)]);
        Assert.Equal("# Netscape HTTP Cookie File\n.a.example\tTRUE\t/\tTRUE\t5\tn\tv\nb.example\tFALSE\t/p\tFALSE\t0\tm\tw\n", text);
        Assert.Equal("", CookieFile.Write([]));
    }

    private sealed class FakeBrowser : IStreamBrowser
    {
        public PageVideos Videos { get; set; } = new("", "", [], new Dictionary<string, string>());
        public int Opened { get; private set; }
        public bool NeverFinds { get; set; }
        public bool WasStopped { get; private set; }

        public async Task<PageVideos> WatchAsync(string link, Action<string> log, CancellationToken cancel)
        {
            Opened++;
            using var stopped = cancel.Register(() => WasStopped = true);
            if (NeverFinds)
                await Task.Delay(Timeout.Infinite, cancel);
            return Videos;
        }

        public void ShowPage()
        {
        }
    }

    private sealed class FakeTool : IVideoTool
    {
        public List<IReadOnlyList<string>> Asked { get; } = [];
        public string Answer { get; set; } = "";
        public string? Error { get; set; }
        public string? Cookies { get; private set; }
        public int Code { get; set; }

        public Task<int> RunAsync(IReadOnlyList<string> arguments, Action<string> output, Action<string> error, CancellationToken cancel)
        {
            Asked.Add(arguments);
            if (arguments.FirstOrDefault(a => a.StartsWith("--cookies=", StringComparison.Ordinal)) is { } cookies)
                Cookies = File.ReadAllText(cookies["--cookies=".Length..]);
            if (Error is not null)
                error(Error);
            output(Answer);
            return Task.FromResult(Code);
        }
    }
}

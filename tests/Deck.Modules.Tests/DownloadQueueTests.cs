using Deck.Core.Tests;
using Deck.Modules.VideoDownloader;

namespace Deck.Modules.Tests;

public sealed class DownloadQueueTests : IDisposable
{
    private const string OneVideo = """{"title":"A film","id":"1"}""";
    private const string ThreeVideos = """{"title":"A list","entries":[{"id":"1"},{"id":"2"},{"id":"3"}]}""";
    private readonly TempFolder folder = new();
    private readonly FakeTool tool = new();

    public void Dispose() => folder.Dispose();

    private DownloadQueue New() => new(tool, () => new(null, null), folder["deck"], action => action());

    [Fact]
    public void A_video_is_looked_up_and_saved()
    {
        tool.Answer = OneVideo;
        var item = New().Add(new("https://a.example/"), "480p", folder["videos"]);
        Assert.Equal((DownloadState.Done, "A film", "Saved", @"C:\v\film.mp4"), (item.State, item.Title, item.Detail, item.File));
        Assert.Contains("--no-playlist", tool.Asked[1]);
        Assert.Empty(Directory.GetDirectories(folder["deck/unfinished"]));
    }

    [Theory]
    [InlineData("all", "--yes-playlist")]
    [InlineData("one", "--no-playlist")]
    public void A_playlist_asks_first(string choice, string option)
    {
        tool.Answer = ThreeVideos;
        var item = New().Add(new("https://www.youtube.com/watch?v=1&list=2"), "480p", folder["videos"]);
        Assert.Equal((DownloadState.Asking, "All 3", true), (item.State, item.AllText, item.CanChooseOne));
        Assert.Single(tool.Asked);
        item.ChooseCommand.Execute(choice);
        Assert.Equal(DownloadState.Done, item.State);
        Assert.Contains(option, tool.Asked[1]);
    }

    [Fact]
    public void A_stream_from_the_browser_needs_no_look()
    {
        var item = New().Add(new("https://cdn.example/a.m3u8", "https://a.example/", "The page"), "480p", folder["videos"]);
        Assert.Equal((DownloadState.Done, "The page"), (item.State, item.Title));
        Assert.Single(tool.Asked);
    }

    [Fact]
    public void A_failure_says_why_and_can_be_tried_again()
    {
        (tool.Code, tool.Error) = (1, "ERROR: Unsupported URL: https://a.example/");
        var item = New().Add(new("https://a.example/"), "480p", folder["videos"]);
        Assert.Equal((DownloadState.Failed, "No video was found on this page.", true), (item.State, item.Detail, item.CanRetry));
        Assert.Equal(["Link: https://a.example/", "Quality: 480p", "Problem: No video was found on this page.", tool.Error], item.Error.Split(Environment.NewLine));
        var next = New();
        next.Load();
        Assert.Equal(item.Error, next.Items[0].Error);
        (tool.Code, tool.Error, tool.Answer) = (0, null, OneVideo);
        item.RetryCommand.Execute(null);
        Assert.Equal((DownloadState.Done, false), (item.State, item.HasError));
    }

    [Theory]
    [InlineData("https://a.example/", "ERROR: Unsupported URL: x", true)]
    [InlineData("https://a.example/", "ERROR: [generic] Got HTTP Error 403 caused by Cloudflare anti-bot challenge", true)]
    [InlineData("https://a.example/", "ERROR: This video is DRM protected", false)]
    [InlineData("https://a.example/", "ERROR: [x] 1: Please log in", false)]
    [InlineData("https://a.example/v.m3u8", "ERROR: HTTP Error 403: Forbidden", false)]
    public void Only_a_page_that_a_browser_may_open_is_handed_on(string link, string error, bool isHandedOn)
    {
        (tool.Code, tool.Error) = (1, error);
        var queue = New();
        List<DownloadItem> handedOn = [];
        queue.NeedsBrowser += handedOn.Add;
        var item = queue.Add(new(link), "480p", folder["videos"]);
        Assert.Equal(isHandedOn ? [item] : [], handedOn);
        Assert.Equal((DownloadState.Failed, true), (item.State, item.HasError));
    }

    [Theory]
    [InlineData(true, "--yes-playlist")]
    [InlineData(false, "--no-playlist")]
    public void What_was_detected_is_not_looked_up_again(bool whole, string option)
    {
        var item = New().Add(new("https://www.youtube.com/playlist?list=L", Title: "Songs"), "480p", folder["videos"], whole, 3);
        Assert.Equal((DownloadState.Done, "Songs", 3), (item.State, item.Title, item.Count));
        Assert.Contains(option, Assert.Single(tool.Asked));
    }

    [Fact]
    public async Task Two_run_at_a_time_and_a_cancelled_one_lets_the_next_go()
    {
        tool.Hold = true;
        var queue = New();
        VideoSource Stream(int n) => new($"https://cdn.example/{n}.m3u8", "https://a.example/");
        var items = Enumerable.Range(1, 3).Select(n => queue.Add(Stream(n), "480p", folder["videos"])).ToList();
        Assert.Equal([DownloadState.Downloading, DownloadState.Downloading, DownloadState.Waiting], items.Select(i => i.State));
        Assert.True(queue.IsBusy);
        items[0].CancelCommand.Execute(null);
        for (var tries = 0; items[2].State == DownloadState.Waiting && tries < 200; tries++)
            await Task.Delay(10);
        Assert.Equal([DownloadState.Stopped, DownloadState.Downloading, DownloadState.Downloading], items.Select(i => i.State));
        queue.StopAll();
    }

    [Fact]
    public void The_list_is_there_the_next_time()
    {
        tool.Answer = ThreeVideos;
        var queue = New();
        queue.Add(new("https://a.example/list"), "720p", folder["videos"]);
        queue.Add(new("https://cdn.example/a.m3u8", "https://a.example/", "The page", "Browser/1") { Cookies = "secret cookies" }, "480p", folder["videos"]);
        Assert.DoesNotContain("secret cookies", folder.Read("deck/downloads.json"), StringComparison.Ordinal);
        var next = New();
        next.Load();
        Assert.Equal([DownloadState.Done, DownloadState.Stopped], next.Items.Select(i => i.State));
        Assert.Equal(new("https://cdn.example/a.m3u8", "https://a.example/", "The page", "Browser/1"), next.Items[0].Source);
        Assert.Equal(("720p", 3, true), (next.Items[1].Quality, next.Items[1].Count, next.Items[1].CanRetry));
    }

    [Fact]
    public void An_incognito_download_is_saved_and_leaves_nothing_behind()
    {
        tool.Answer = OneVideo;
        var queue = New();
        var told = 0;
        queue.SavedPrivately += () => told++;
        queue.Add(new("https://secret.example/", IsPrivate: true), "480p", folder["videos"]);
        Assert.Equal(1, told);
        Assert.Empty(queue.Items);
        Assert.All(tool.Asked, asked => Assert.Contains("--no-cache-dir", asked));
        AssertNoTrace();
    }

    [Fact]
    public void A_failed_incognito_download_can_be_tried_again_but_is_not_written_down()
    {
        (tool.Code, tool.Error) = (1, "ERROR: nothing");
        var queue = New();
        var item = queue.Add(new("https://secret.example/a.m3u8", "https://secret.example/", "A film", IsPrivate: true), "480p", folder["videos"]);
        Assert.True(item.CanRetry && item.HasError);
        AssertNoTrace();
        var next = New();
        next.Load();
        Assert.Empty(next.Items);
    }

    private void AssertNoTrace()
    {
        Assert.Empty(Directory.GetDirectories(folder["deck/unfinished"]));
        foreach (var file in Directory.GetFiles(folder["deck"], "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("secret", File.ReadAllText(file), StringComparison.Ordinal);
            Assert.DoesNotContain("A film", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    private sealed class FakeTool : IVideoTool
    {
        public List<IReadOnlyList<string>> Asked { get; } = [];
        public string Answer { get; set; } = "";
        public string? Error { get; set; }
        public int Code { get; set; }
        public bool Hold { get; set; }

        public async Task<int> RunAsync(IReadOnlyList<string> arguments, Action<string> output, Action<string> error, CancellationToken cancel)
        {
            Asked.Add(arguments);
            if (Hold)
                await Task.Delay(Timeout.Infinite, cancel);
            if (Error is not null)
                error(Error);
            else if (arguments.Contains("-J"))
                output(Answer);
            else
                output(YtDlpOutput.FileMark + @"C:\v\film.mp4");
            return Code;
        }
    }
}

using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Deck.Core.Tests;
using Deck.Modules.VideoDownloader;

namespace Deck.Modules.Tests;

/// <summary>What is asked of yt-dlp, what it answers, and how it gets here.</summary>
public class VideoToolTests
{
    private static readonly Helpers None = new(null, null);

    [Theory]
    [InlineData(" https://example.com/watch?v=1&list=2 ", "https://example.com/watch?v=1&list=2")]
    [InlineData("example.com/clip", "https://example.com/clip")]
    [InlineData("http://example.com/", "http://example.com/")]
    [InlineData("", null)]
    [InlineData("a video", null)]
    [InlineData("file:///C:/Windows/win.ini", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("--exec=calc", null)]
    public void Reads_web_addresses_only(string text, string? link) => Assert.Equal(link, VideoLink.Read(text));

    [Fact]
    public void The_address_comes_last_and_cannot_be_an_option()
    {
        Assert.Equal(["--", "https://a.example/"], YtDlpArguments.Probe(new("https://a.example/"), None).TakeLast(2));
        Assert.Equal(["--", "https://a.example/"], YtDlpArguments.Download(new("https://a.example/"), "480p", false, @"C:\v", @"C:\w", None).TakeLast(2));
    }

    [Theory]
    [InlineData("Best", "res,vcodec:h264,acodec:aac,channels:2")]
    [InlineData("1080p", "res:1080,vcodec:h264,acodec:aac,channels:2")]
    [InlineData("480p", "res:480,vcodec:h264,acodec:aac,channels:2")]
    public void The_quality_is_asked_for(string quality, string sort) =>
        Assert.Contains(sort, YtDlpArguments.Download(new("https://a.example/"), quality, false, @"C:\v", @"C:\w", None));

    [Fact]
    public void Sound_only_is_mp3()
    {
        Assert.Contains("mp3", YtDlpArguments.Download(new("https://a.example/"), "Sound only", false, @"C:\v", @"C:\w", None));
        Assert.Contains("mp3", YtDlpArguments.Download(new("https://a.example/t.mp3", "https://a.example/", IsSound: true), "480p", false, @"C:\v", @"C:\w", None));
    }

    [Fact]
    public void A_stream_is_asked_for_as_the_browser_did_and_named_after_its_page()
    {
        var source = new VideoSource("https://cdn.example/master.m3u8", "https://a.example/film", "100% real: a/b\n", "Browser/1");
        var asked = YtDlpArguments.Download(source, "480p", false, @"C:\v", @"C:\w", None);
        Assert.Contains("--referer=https://a.example/film", asked);
        Assert.Contains("--user-agent=Browser/1", asked);
        Assert.Contains($"100%% real a b [{source.Mark}]%(height& {{}}p|)s.%(ext)s", asked);
    }

    [Fact]
    public void Reads_progress()
    {
        Assert.Equal(new ProgressLine(0.25, 2000000, false, null), YtDlpOutput.Read("DECK-PROGRESS 25|100|NA|2000000.0|avc1|NA"));
        Assert.Equal(new ProgressLine(0.5, null, true, 3), YtDlpOutput.Read("DECK-PROGRESS 50|NA|100.0|NA|none|3"));
        Assert.Equal(new ProgressLine(null, null, false, null), YtDlpOutput.Read("DECK-PROGRESS 50|NA|NA|NA|NA|NA"));
        Assert.Equal(new FileLine(@"C:\v\a | b.mp4"), YtDlpOutput.Read(@"DECK-FILE C:\v\a | b.mp4"));
        Assert.Null(YtDlpOutput.Read("[youtube] something"));
    }

    [Theory]
    [InlineData("ERROR: Unsupported URL: https://a.example/", "No video was found on this page.")]
    [InlineData("ERROR: [youtube] abc: Private video. Sign in if you've been granted access to this video", "The site asks for a sign-in for this video, which Deck does not do.")]
    [InlineData("ERROR: [x] abc: This video is DRM protected", "This video is copy-protected, so it cannot be downloaded.")]
    [InlineData("ERROR: [x] abc: Odd thing. Report it", "Odd thing. If other videos fail too, right-click Video downloader and choose Update yt-dlp.")]
    [InlineData("WARNING: nothing much", null)]
    [InlineData("ERROR: [generic] Got HTTP Error 403 caused by Cloudflare anti-bot challenge; try again with  --extractor-args \"generic:impersonate\"", "The site only lets a real browser in. Paste the link and choose Detect, then Show the page if it asks you to confirm anything.")]
    [InlineData("ERROR: [youtube] a1: Sign in to confirm you're not a bot. Use --cookies", "The site asks for a sign-in for this video, which Deck does not do.")]
    [InlineData("ERROR: unable to download video data: HTTP Error 403: Forbidden", "The site refused, which often means that the stream's address has expired. Detect it again.")]
    public void Says_what_went_wrong(string line, string? expected) => Assert.Equal(expected, YtDlpOutput.Problem(line));

    [Fact]
    public void A_chosen_name_is_used_and_never_takes_another_files()
    {
        using var folder = new TempFolder();
        folder.Write("50% off.mkv", "");
        IReadOnlyList<string> Named(string name) => YtDlpArguments.Download(new("https://a.example/") { Name = name }, "480p", false, folder.Path, @"C:\w", None);
        Assert.Contains("My film.%(ext)s", Named("My film"));
        Assert.Contains("50%% off (2).%(ext)s", Named("50% off"));
        Assert.Contains(".. .. x.%(ext)s".TrimStart('.', ' '), Named("../../x"));
    }

    [Fact]
    public void Lists_the_qualities_a_video_has()
    {
        const string json = """{"formats":[{"vcodec":"none","tbr":128},{"vcodec":"avc1.4","height":360,"width":640,"tbr":500},{"vcodec":"vp9","height":720,"width":1280,"tbr":9000},{"vcodec":"avc1.6","height":720,"width":1280,"tbr":2200},{"height":1920,"width":1080}]}""";
        Assert.Equal([new("1080p", "1080p"), new("720p", "720p, 2.2 Mb/s"), new("360p", "360p, 0.5 Mb/s")], VideoProbe.Qualities(json));
        Assert.Empty(VideoProbe.Qualities("""{"title":"x"}"""));
    }

    [Fact]
    public void Counts_the_videos_at_an_address()
    {
        Assert.Equal(new VideoProbe("One", 1, false), VideoProbe.Read("""{"title":"One","id":"1"}"""));
        Assert.Equal(new VideoProbe("List", 3, false), VideoProbe.Read("""{"title":"List","entries":[{"id":"1"},null,{"title":"Tab","entries":[{"id":"2"},{"id":"3"}]}]}"""));
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc&list=PL1", true)]
    [InlineData("https://youtu.be/abc?list=PL1", true)]
    [InlineData("https://www.youtube.com/playlist?list=PL1", false)]
    public void Knows_when_a_playlist_address_names_a_video(string link, bool names) => Assert.Equal(names, VideoProbe.NamesOneVideo(link));

    [Fact]
    public async Task Yt_dlp_is_kept_when_it_is_the_published_file()
    {
        using var folder = new TempFolder();
        byte[] program = [1, 2, 3];
        var installer = new YtDlpInstaller(Serving(program, Convert.ToHexString(SHA256.HashData(program)).ToLowerInvariant()), folder.Path);
        await installer.InstallAsync(new Progress<double>());
        Assert.Equal(program, File.ReadAllBytes(installer.Program));
    }

    [Fact]
    public async Task Any_other_file_is_not_kept_and_the_old_one_stays()
    {
        using var folder = new TempFolder();
        folder.Write("yt-dlp.exe", "old");
        var installer = new YtDlpInstaller(Serving([1, 2, 3], new('0', 64)), folder.Path);
        await Assert.ThrowsAsync<DownloadException>(() => installer.InstallAsync(new Progress<double>()));
        Assert.Equal("old", folder.Read("yt-dlp.exe"));
        Assert.False(folder.Has("yt-dlp.exe.part"));
    }

    private static HttpClient Serving(byte[] program, string sum) => new(new Served(address => address.EndsWith("SHA2-256SUMS", StringComparison.Ordinal)
        ? new StringContent($"{new string('a', 64)}  yt-dlp\n{sum}  yt-dlp.exe\n") : new ByteArrayContent(program)));

    private sealed class Served(Func<string, HttpContent> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = answer(request.RequestUri!.AbsoluteUri) });
    }
}

using System.Net;
using System.Net.Http;
using Deck.App.Platform;
using Deck.App.Settings;
using Deck.App.Updates;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class UpdateTests : IDisposable
{
    private sealed class Feed : IUpdateFeed
    {
        public bool IsInstalled { get; set; } = true;
        public string? Pending { get; set; }
        public string? Newest { get; set; }
        public Exception? Fails { get; set; }
        public TaskCompletionSource? Hold { get; set; }
        public int Checks { get; private set; }
        public int Downloads { get; private set; }
        public List<string> Applied { get; } = [];

        public async Task<string?> CheckAsync()
        {
            Checks++;
            if (Hold is { } hold)
                await hold.Task;
            return Fails is null ? Newest : throw Fails;
        }

        public Task DownloadAsync()
        {
            Downloads++;
            Pending = Newest;
            return Task.CompletedTask;
        }

        public void ApplyAfterExit(bool restart) => Applied.Add($"{Pending} {(restart ? "restart" : "stay closed")}");
    }

    private readonly TempFolder folder = new();
    private readonly ManualClock clock = new();
    private readonly Feed feed = new();
    private readonly List<string> ready = [];
    private bool isOn = true;

    public void Dispose() => folder.Dispose();

    private UpdateService Start()
    {
        var updates = new UpdateService(feed, () => isOn, folder["root/update-tried.txt"], clock, new Log(folder["logs"]));
        updates.BecameReady += ready.Add;
        return updates;
    }

    [Fact]
    public async Task New_version_is_downloaded_and_waits()
    {
        feed.Newest = "1.1.0";
        var updates = Start();
        await updates.CheckAsync();
        Assert.Equal((UpdateState.Ready, "1.1.0"), (updates.State, updates.Version));
        Assert.Equal(["1.1.0"], ready);
        Assert.Empty(feed.Applied);

        await updates.CheckAsync();
        Assert.Equal(1, feed.Downloads);
        Assert.Equal(["1.1.0"], ready);
    }

    [Fact]
    public async Task Newer_version_replaces_the_one_that_waits()
    {
        feed.Newest = "1.1.0";
        var updates = Start();
        await updates.CheckAsync();
        feed.Newest = "1.2.0";
        await updates.CheckAsync();
        Assert.Equal("1.2.0", updates.Version);
        Assert.Equal(["1.1.0", "1.2.0"], ready);
    }

    [Fact]
    public async Task Nothing_new_is_said_with_the_time()
    {
        var updates = Start();
        await updates.CheckAsync();
        Assert.Equal((UpdateState.Idle, clock.Now), (updates.State, updates.Checked!.Value));
        Assert.Equal(0, feed.Downloads);
    }

    [Fact]
    public async Task Copy_that_was_not_installed_never_asks()
    {
        feed.IsInstalled = false;
        feed.Pending = "1.1.0";
        var updates = Start();
        Assert.Equal(UpdateState.NotInstalled, updates.State);
        clock.Now += TimeSpan.FromDays(2);
        updates.Tick();
        await updates.CheckAsync();
        Assert.False(updates.ApplyAtStart());
        Assert.False(updates.Restart());
        updates.ApplyAtExit();
        Assert.Equal(0, feed.Checks);
        Assert.Empty(feed.Applied);
    }

    [Fact]
    public void Looks_soon_after_starting_and_then_daily()
    {
        var updates = Start();
        updates.Tick();
        Assert.Equal(0, feed.Checks);
        clock.Now += TimeSpan.FromMinutes(1);
        updates.Tick();
        updates.Tick();
        Assert.Equal(1, feed.Checks);
        clock.Now += TimeSpan.FromHours(23);
        updates.Tick();
        Assert.Equal(1, feed.Checks);
        clock.Now += TimeSpan.FromHours(1);
        updates.Tick();
        Assert.Equal(2, feed.Checks);
    }

    [Fact]
    public async Task Turned_off_means_only_by_hand()
    {
        (isOn, feed.Newest) = (false, "1.1.0");
        var updates = Start();
        clock.Now += TimeSpan.FromDays(2);
        updates.Tick();
        Assert.Equal(0, feed.Checks);

        await updates.CheckAsync();
        Assert.Equal(UpdateState.Ready, updates.State);
        updates.ApplyAtExit();
        Assert.False(Start().ApplyAtStart());
        Assert.Empty(feed.Applied);
        Assert.True(updates.Restart());
        Assert.Equal(["1.1.0 restart"], feed.Applied);
    }

    [Fact]
    public async Task Failure_is_explained_and_tried_again_later()
    {
        feed.Fails = new HttpRequestException("secret detail");
        var updates = Start();
        await updates.CheckAsync();
        Assert.Equal(UpdateState.Failed, updates.State);
        Assert.Equal("GitHub could not be reached. Check that this PC is online.", updates.Problem);

        feed.Fails = new HttpRequestException("", null, HttpStatusCode.Forbidden);
        await updates.CheckAsync();
        Assert.Equal("GitHub has had too many requests from this network for now. Deck will try again later.", updates.Problem);

        feed.Fails = null;
        clock.Now += TimeSpan.FromMinutes(59);
        updates.Tick();
        Assert.Equal(2, feed.Checks);
        clock.Now += TimeSpan.FromMinutes(1);
        updates.Tick();
        Assert.Equal((3, UpdateState.Idle, null), (feed.Checks, updates.State, updates.Problem));
    }

    [Fact]
    public async Task Failed_check_does_not_hide_a_version_that_waits()
    {
        feed.Newest = "1.1.0";
        var updates = Start();
        await updates.CheckAsync();
        feed.Fails = new HttpRequestException();
        await updates.CheckAsync();
        Assert.Equal((UpdateState.Ready, "1.1.0"), (updates.State, updates.Version));
    }

    [Fact]
    public async Task Second_check_waits_for_the_first()
    {
        feed.Hold = new();
        var updates = Start();
        var first = updates.CheckAsync();
        Assert.Equal(UpdateState.Checking, updates.State);
        await updates.CheckAsync();
        Assert.Equal(1, feed.Checks);
        feed.Hold.SetResult();
        await first;
        Assert.Equal(UpdateState.Idle, updates.State);
    }

    [Fact]
    public void Waiting_version_is_put_in_place_at_start_only_once()
    {
        feed.Pending = "1.1.0";
        Assert.True(Start().ApplyAtStart());
        // It did not work, so the old version starts again with the new one still waiting.
        var again = Start();
        Assert.False(again.ApplyAtStart());
        Assert.Equal(["1.1.0 restart"], feed.Applied);
        Assert.Equal((UpdateState.Ready, "1.1.0"), (again.State, again.Version));

        feed.Pending = "1.2.0";
        Assert.True(Start().ApplyAtStart());
    }

    [Fact]
    public void Start_goes_on_when_the_attempt_cannot_be_written_down()
    {
        folder.Write("root", "a file where the folder should be");
        feed.Pending = "1.1.0";
        Assert.False(Start().ApplyAtStart());
        Assert.Empty(feed.Applied);
    }

    [Fact]
    public void Waiting_version_is_put_in_place_at_exit()
    {
        feed.Pending = "1.1.0";
        Start().ApplyAtExit();
        Assert.Equal(["1.1.0 stay closed"], feed.Applied);
    }

    [Fact]
    public async Task Settings_show_the_state_and_offer_the_button_when_ready()
    {
        var machine = new LiveSettings<MachineSettings>(new JsonFileStore(folder["root"], clock), "machine.json");
        var (updates, restarts, pages) = (Start(), 0, new List<string>());
        using var about = new AboutViewModel(updates, machine, () => restarts++, pages.Add);
        Assert.Equal("Not checked since Deck started.", about.Status);
        Assert.False(about.IsReady);

        feed.Newest = "1.1.0";
        var changes = 0;
        about.PropertyChanged += (_, _) => changes++;
        await about.CheckNowCommand.ExecuteAsync(null);
        Assert.True(changes > 0 && about.IsReady);
        Assert.StartsWith("Deck 1.1.0 is ready.", about.Status);
        about.RestartCommand.Execute(null);
        Assert.Equal(1, restarts);

        about.CheckForUpdates = false;
        Assert.False(machine.Current.CheckForUpdates);
        about.OpenPageCommand.Execute("releases");
        about.OpenPageCommand.Execute("");
        Assert.Equal([$"{BuildInfo.Repository}/releases", BuildInfo.Repository], pages);
    }

    [Theory]
    [InlineData(true, true, "Deck.exe")]
    [InlineData(true, false, @"current\Deck.exe")]
    [InlineData(false, true, @"current\Deck.exe")]
    public void Windows_starts_the_launcher_that_updates_leave_in_place(bool hasUpdater, bool hasLauncher, string expected)
    {
        folder.Write(@"current\Deck.exe", "");
        if (hasUpdater)
            folder.Write("Update.exe", "");
        if (hasLauncher)
            folder.Write("Deck.exe", "");
        Assert.Equal($"\"{folder[expected]}\"", StartupService.CommandFor(folder[@"current\Deck.exe"]));
    }

    [Fact]
    public void Uninstalling_only_removes_its_own_startup_entry()
    {
        folder.Write(@"current\Deck.exe", "");
        folder.Write("Update.exe", "");
        var program = folder[@"current\Deck.exe"];
        Assert.True(StartupService.IsOurs($"\"{folder["Deck.exe"]}\"", program));
        Assert.True(StartupService.IsOurs($"\"{program.ToUpperInvariant()}\"", program));
        Assert.False(StartupService.IsOurs(@"""C:\elsewhere\Deck.exe""", program));
        Assert.False(StartupService.IsOurs(null, program));
    }
}

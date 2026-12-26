using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Windows;
using Deck.App.Live;
using Deck.App.Toolbar;
using Deck.Core.Apps;
using Deck.Core.Live;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

[Collection(TestApplication.Collection)]
public sealed class LiveAppTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly ManualClock clock = new() { Now = new(2026, 12, 26, 14, 5, 0, TimeSpan.Zero) };
    private readonly JsonFileStore store;
    private readonly AppSettingsRegistry registry;
    private readonly CultureInfo culture = CultureInfo.CurrentCulture;

    public LiveAppTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");
        store = new(folder.Path, clock);
        registry = new(store, store);
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = culture;
        folder.Dispose();
    }

    private void Set<T>(AppDescriptor app, string key, T value) => Assert.True(registry.For(app).TrySet(key, SettingDefinition.Json(value), out _));

    [Fact]
    public void Clock_follows_its_settings()
    {
        var app = new ClockApp(clock, registry.For);
        Assert.Equal(("14:05", "Sat 26"), (app.Reading, app.Sign));
        Set(ClockApp.Description, "hours", "12 hours");
        Set(ClockApp.Description, "date", false);
        Assert.Equal(("2:05", (string?)null), (app.Reading, app.Sign));
        Assert.StartsWith("2:05 pm", app.Time, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((DayOfWeek.Monday, "Mon"), (app.Days[0].Date.DayOfWeek, app.WeekDays[0]));
        Set(ClockApp.Description, "week", "Sunday");
        Assert.Equal((DayOfWeek.Sunday, "Sun"), (app.Days[0].Date.DayOfWeek, app.WeekDays[0]));
    }

    [Fact]
    public void Calendar_moves_on_at_midnight_unless_another_month_is_open()
    {
        var app = new ClockApp(clock, registry.For);
        Assert.Equal(26, app.Days.Single(d => d.IsToday).Number);
        clock.Now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        app.Tick();
        Assert.Equal("January 2027", app.MonthName);
        app.NextCommand.Execute(null);
        clock.Now = clock.Now.AddDays(1);
        app.Tick();
        Assert.Equal("February 2027", app.MonthName);
        app.TodayCommand.Execute(null);
        app.PreviousCommand.Execute(null);
        Assert.Equal("December 2026", app.MonthName);
    }

    private sealed class Meter : ISystemMeter
    {
        public ProcessorTimes Times { get; set; }
        public ProcessorTimes Processor() => Times;
        public (ulong, ulong) Memory() => (8UL << 30, 16UL << 30);
    }

    [Fact]
    public void System_shows_the_chosen_value()
    {
        var meter = new Meter();
        var app = new SystemApp(meter, registry.For);
        app.Tick();
        Assert.Null(app.Reading);
        meter.Times = new(75, 100, 0);
        app.Tick();
        Assert.Equal(("25%", "CPU", "50%", "8.0 of 16.0 GB in use"), (app.Reading, app.Sign, app.Memory, app.MemoryDetail));
        Set(SystemApp.Description, "show", "Memory");
        Assert.Equal(("50%", "RAM"), (app.Reading, app.Sign));
    }

    [Fact]
    public void The_real_meter_reads_something_sensible()
    {
        var (used, all) = new SystemMeter().Memory();
        Assert.InRange(used, 1UL, all);
        var times = new SystemMeter().Processor();
        Assert.True(times.Kernel >= times.Idle && times.Idle > 0);
    }

    private sealed class Service : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        public bool IsOffline { get; set; }
        public double Now { get; set; } = 7.4;
        public TaskCompletionSource? Wait { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked.Add(request.RequestUri!.Host);
            if (Wait is not null)
                await Wait.Task;
            if (IsOffline)
                throw new HttpRequestException("no");
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri.Host.StartsWith("geo", StringComparison.Ordinal)
                    ? """{"results":[{"name":"Town","latitude":1.5,"longitude":2.5}]}"""
                    : $$$"""{"current":{"temperature_2m":{{{Now.ToString(CultureInfo.InvariantCulture)}}},"apparent_temperature":4,"weather_code":61,"is_day":1,"wind_speed_10m":12},"daily":{"time":["2026-12-26"],"weather_code":[61],"temperature_2m_max":[8],"temperature_2m_min":[-0.3],"precipitation_probability_max":[80]}}"""),
            };
        }
    }

    [Fact]
    public async Task Weather_asks_nothing_without_a_place_and_then_only_when_it_is_time()
    {
        var service = new Service();
        var app = new WeatherApp(new(new(service)), new(store, "weather.json"), clock, registry.For);
        await app.TickAsync();
        Assert.Empty(service.Asked);
        Assert.True(app.IsChoosing);

        app.Search = "town";
        await app.FindCommand.ExecuteAsync(null);
        app.ChooseCommand.Execute(Assert.Single(app.Found));
        service.Asked.Clear();
        await app.TickAsync();
        await app.TickAsync();
        Assert.Equal(["api.open-meteo.com"], service.Asked);
        Assert.Equal(("7°", "🌧", "Town", false), (app.Reading, app.Sign, app.PlaceName, app.IsChoosing));
        Assert.Equal(new DayRow("Today", "🌧", "Rain", "8°", "0°", "80%"), Assert.Single(app.Days));

        // A failure keeps the forecast for a while, and does not ask again at once.
        clock.Now += TimeSpan.FromMinutes(31);
        service.IsOffline = true;
        await app.TickAsync();
        await app.TickAsync();
        Assert.Equal((2, "7°"), (service.Asked.Count, app.Reading));
        Assert.NotNull(app.Error);
        clock.Now += TimeSpan.FromHours(3);
        await app.TickAsync();
        Assert.Null(app.Reading);

        service.IsOffline = false;
        app.Invoke("refresh");
        await app.TickAsync();
        Assert.Equal(("7°", (string?)null), (app.Reading, app.Error));

        app.RemovePlaceCommand.Execute(null);
        service.Asked.Clear();
        clock.Now += TimeSpan.FromDays(1);
        await app.TickAsync();
        Assert.Empty(service.Asked);
        Assert.Null(app.Reading);
    }

    [Fact]
    public async Task An_answer_for_the_place_before_is_dropped()
    {
        var service = new Service { Wait = new() };
        var app = new WeatherApp(new(new(service)), new(store, "weather.json"), clock, registry.For);
        app.ChooseCommand.Execute(new Place("First", 1, 1));
        var first = app.TickAsync();
        app.ChooseCommand.Execute(new Place("Second", 2, 2));
        service.Wait.SetResult();
        await first;
        Assert.Null(app.Reading);
        await app.TickAsync();
        Assert.Contains("Second", app.InWords);
    }

    private sealed class Copies : IClipboardWatch
    {
        public event Action? Changed;
        public bool IsStarted { get; private set; }
        public string? Text { get; set; }
        public void Start() => IsStarted = true;
        public void Stop() => IsStarted = false;
        public string? Read() => Text;
        public bool Write(string text) { Copy(text); return true; }
        public void Copy(string? text) { Text = text; Changed?.Invoke(); }
    }

    [Fact]
    public void Clipboard_history_waits_to_be_turned_on_and_forgets_when_turned_off()
    {
        var copies = new Copies();
        var app = new ClipboardApp(copies, registry.For);
        app.Allow(true);
        copies.Copy("before");
        Assert.False(copies.IsStarted);
        Assert.Empty(app.Items);

        app.IsOn = true;
        Assert.True(copies.IsStarted);
        copies.Copy("one");
        copies.Copy(null);
        copies.Copy("two");
        Assert.Equal(["two", "one"], app.Items.Select(i => i.Text));
        app.CopyCommand.Execute(app.Items[1]);
        Assert.Equal(["one", "two"], app.Items.Select(i => i.Text));
        app.RemoveCommand.Execute(app.Items[0]);
        Assert.Equal(["two"], app.Items.Select(i => i.Text));
        Assert.DoesNotContain("two", string.Concat(Directory.GetFiles(folder.Path, "*", SearchOption.AllDirectories).Select(File.ReadAllText)));

        app.Allow(false);
        Assert.False(copies.IsStarted);
        Assert.Empty(app.Items);
    }

    [Fact]
    public void Text_that_its_program_marked_as_private_is_not_read()
    {
        static DataObject Copied(string? mark = null, int? value = null)
        {
            var data = new DataObject(DataFormats.UnicodeText, "secret");
            if (mark is not null)
                data.SetData(mark, new MemoryStream(BitConverter.GetBytes(value ?? 0)));
            return data;
        }

        TestApplication.Run(_ =>
        {
            Assert.Equal("secret", ClipboardWatch.TextOf(Copied()));
            Assert.Equal("secret", ClipboardWatch.TextOf(Copied("CanIncludeInClipboardHistory", 1)));
            Assert.Null(ClipboardWatch.TextOf(Copied("CanIncludeInClipboardHistory", 0)));
            Assert.Null(ClipboardWatch.TextOf(Copied("ExcludeClipboardContentFromMonitorProcessing", 1)));
            Assert.Null(ClipboardWatch.TextOf(Copied("Clipboard Viewer Ignore")));
            Assert.Null(ClipboardWatch.TextOf(new DataObject(DataFormats.FileDrop, new[] { "x" })));
        });
    }

    private sealed class LiveFake : IDeckApp, ILiveApp
    {
        public AppDescriptor Descriptor { get; } = new("live", "Live", AppKind.BuiltIn, "i", [], []);
        public string? Reading { get; set; } = "1%";
        public string? Sign => "S";
        public string? InWords => "one";
        public event PropertyChangedEventHandler? PropertyChanged;
        public object CreatePanel(AppSettings settings) => "panel";
        public void Invoke(string actionId) { }
        public void Say(string? reading) { Reading = reading; PropertyChanged?.Invoke(this, new(nameof(Reading))); }
    }

    [Fact]
    public void A_live_app_has_its_value_on_an_island_of_its_own()
    {
        var machine = new LiveSettings<MachineSettings>(store, "machine.json");
        var (live, plain) = (new LiveFake(), new FakeApp("plain"));
        var catalog = new AppCatalog([live, plain], machine);
        var bar = new ToolbarViewModel(catalog, registry, machine, new Deck.App.Platform.ItemLauncher(), new FakeWindows());
        Assert.Equal(["plain"], bar.Apps.Select(a => a.Id));
        var item = Assert.Single(bar.Live);
        Assert.Equal(("1%", "S", "Live: one"), (item.Reading, item.Sign, item.Tip));
        live.Say("2%");
        Assert.Equal("2%", item.Reading);
        live.Say(null);
        Assert.False(item.HasReading);
        bar.ActivateApp("live");
        Assert.True(item.IsSelected);

        live.Say("3%");
        catalog.Update("live", s => s with { Icon = "x" });
        Assert.Equal((null, "x"), (bar.Live[0].Reading, bar.Live[0].Glyph));
        catalog.Update("live", s => s with { Icon = null });
        Assert.Equal("3%", bar.Live[0].Reading);
        catalog.SetHidden("live", true);
        Assert.Empty(bar.Live);
    }
}

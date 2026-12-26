using System.Net;
using Deck.Core.Live;

namespace Deck.Core.Tests.Live;

public sealed class LiveTests
{
    [Theory]
    [InlineData(2026, 12, DayOfWeek.Monday, "2026-11-30")]
    [InlineData(2026, 12, DayOfWeek.Sunday, "2026-11-29")]
    [InlineData(2026, 2, DayOfWeek.Sunday, "2026-02-01")]
    [InlineData(2028, 2, DayOfWeek.Saturday, "2028-01-29")]
    public void A_month_is_six_weeks_from_the_chosen_first_day(int year, int month, DayOfWeek first, string start)
    {
        var days = Month.Days(year, month, first);
        Assert.Equal((42, DateOnly.Parse(start), first), (days.Count, days[0], days[0].DayOfWeek));
        Assert.Equal(DateTime.DaysInMonth(year, month), days.Count(d => d.Month == month));
    }

    [Fact]
    public void The_first_and_last_months_there_are_do_not_fail()
    {
        Assert.Contains(DateOnly.MinValue, Month.Days(1, 1, DayOfWeek.Sunday));
        Assert.Contains(DateOnly.MaxValue, Month.Days(9999, 12, DayOfWeek.Sunday));
    }

    [Fact]
    public void Load_is_the_part_of_the_time_that_was_not_idle()
    {
        var load = new Load();
        load.Add(new(1000, 1500, 500));
        Assert.Null(load.Now);
        load.Add(new(1060, 1570, 530));
        Assert.Equal(0.4, load.Now!.Value, 6);
        load.Add(new(1060, 1570, 530));
        Assert.Single(load.History);

        // The counters start again after sleep on some PCs.
        load.Add(new(5, 10, 5));
        Assert.Single(load.History);
        load.Add(new(5, 20, 15));
        Assert.Equal(1, load.Now);
        for (ulong i = 1; i < 100; i++)
            load.Add(new(5 + i * 10, 20 + i * 10, 15));
        Assert.Equal((Load.Kept, 0.0), (load.History.Count, load.Now));
    }

    [Fact]
    public void Copied_texts_are_newest_first_without_doubles_and_limited()
    {
        var texts = new CopiedTexts();
        foreach (var text in new[] { "a", "b", "b", "a", "c", " \n", new string('x', CopiedTexts.MaxLength + 1), null })
            texts.Add(text, 3);
        Assert.Equal(["c", "a", "b"], texts.Items);
        Assert.True(texts.Add("d", 3));
        Assert.False(texts.Add("d", 3));
        Assert.Equal(["d", "c", "a"], texts.Items);
        texts.Remove("c");
        texts.Trim(1);
        Assert.Equal(["d"], texts.Items);
        texts.Clear();
        Assert.Empty(texts.Items);
    }

    [Fact]
    public void A_preview_is_one_short_line()
    {
        Assert.Equal("one two three", CopiedTexts.Preview("  one\r\n\ttwo   three\n"));
        Assert.Equal(121, CopiedTexts.Preview(new string('x', 5000)).Length);
    }
}

public sealed class WeatherTests
{
    private sealed class Server(string answer, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string? Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked = request.RequestUri!.AbsoluteUri;
            return answer == "offline" ? throw new HttpRequestException("no") : Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(answer) });
        }
    }

    private const string Days = """
        {"current":{"time":"2026-12-26T12:00","temperature_2m":7.4,"apparent_temperature":4.1,"weather_code":61,"is_day":0,"wind_speed_10m":12.5},
         "daily":{"time":["2026-12-26","2026-12-27"],"weather_code":[61,3],"temperature_2m_max":[8.1,6.0],"temperature_2m_min":[2.2,-1.5],"precipitation_probability_max":[80,null]}}
        """;

    [Fact]
    public async Task Reads_a_forecast_and_sends_no_more_than_a_rough_place()
    {
        var server = new Server(Days);
        var forecast = await new OpenMeteo(new(server)).ForecastAsync(new("Home", 51.123456, -0.98765), false, TestContext.Current.CancellationToken);
        Assert.Equal((7.4, 4.1, 12.5, 61, false), (forecast.Now, forecast.FeelsLike, forecast.Wind, forecast.Code, forecast.IsDay));
        Assert.Equal([new(new(2026, 12, 26), 61, 8.1, 2.2, 80), new(new(2026, 12, 27), 3, 6, -1.5, null)], forecast.Days);
        Assert.Contains("latitude=51.12&longitude=-0.99&", server.Asked);
        Assert.DoesNotContain("fahrenheit", server.Asked);
        Assert.DoesNotContain("Home", server.Asked);
        await new OpenMeteo(new(server)).ForecastAsync(new("Home", 1, 2), true, TestContext.Current.CancellationToken);
        Assert.Contains("fahrenheit", server.Asked);
    }

    [Fact]
    public async Task Finds_places_by_name()
    {
        var server = new Server("""{"results":[{"name":"Paris","latitude":48.85,"longitude":2.35,"country":"France","admin1":"Île-de-France"},{"name":"Singapore","latitude":1.29,"longitude":103.85,"country":"Singapore"}]}""");
        var found = await new OpenMeteo(new(server)).FindAsync(" a & b ", "en", TestContext.Current.CancellationToken);
        Assert.Equal([new("Paris, Île-de-France, France", 48.85, 2.35), new("Singapore", 1.29, 103.85)], found);
        Assert.Contains("name=a%20%26%20b&", server.Asked);
        Assert.Empty(await new OpenMeteo(new(new Server("""{"generationtime_ms":0.5}"""))).FindAsync("x", "en", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("offline", HttpStatusCode.OK, "reached")]
    [InlineData("{}", HttpStatusCode.OK, "understand")]
    [InlineData("<html>", HttpStatusCode.OK, "understand")]
    [InlineData("[]", HttpStatusCode.OK, "understand")]
    [InlineData("{}", HttpStatusCode.InternalServerError, "could not answer")]
    [InlineData("{}", HttpStatusCode.TooManyRequests, "busy")]
    public async Task Every_fault_has_a_reason_to_show(string answer, HttpStatusCode status, string reason)
    {
        var problem = await Assert.ThrowsAsync<WeatherException>(() => new OpenMeteo(new(new Server(answer, status))).ForecastAsync(new("x", 1, 2), false));
        Assert.Contains(reason, problem.Message);
    }

    [Fact]
    public void Every_weather_code_has_words()
    {
        int[] codes = [0, 1, 2, 3, 45, 48, 51, 53, 55, 56, 57, 61, 63, 65, 66, 67, 71, 73, 75, 77, 80, 81, 82, 85, 86, 95, 96, 99];
        Assert.All(codes, code => Assert.NotEqual("Unknown", OpenMeteo.Describe(code).Words));
        Assert.NotEqual(OpenMeteo.Describe(0).Symbol, OpenMeteo.Describe(0, false).Symbol);
    }
}

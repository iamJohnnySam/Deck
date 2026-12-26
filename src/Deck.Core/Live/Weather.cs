using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Deck.Core.Live;

public sealed record Place(string Name, double Latitude, double Longitude);

public sealed record DayForecast(DateOnly Date, int Code, double High, double Low, int? RainChance);

public sealed record Forecast(double Now, double FeelsLike, double Wind, int Code, bool IsDay, IReadOnlyList<DayForecast> Days);

/// <summary>The weather could not be had, for a reason that can be shown.</summary>
public sealed class WeatherException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Open-Meteo, a free weather service that needs no account.</summary>
public sealed class OpenMeteo(HttpClient http)
{
    public async Task<IReadOnlyList<Place>> FindAsync(string name, string language, CancellationToken cancel = default)
    {
        using var answer = await AskAsync($"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(name.Trim())}&count=6&language={Uri.EscapeDataString(language)}&format=json", cancel);
        return Read(answer, root => root.TryGetProperty("results", out var results)
            ? (IReadOnlyList<Place>)[.. results.EnumerateArray().Select(r => new Place(
                string.Join(", ", new[] { "name", "admin1", "country" }.Select(k => r.TryGetProperty(k, out var v) ? v.GetString() : null).Where(s => !string.IsNullOrEmpty(s)).Distinct()),
                r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble()))]
            : []);
    }

    /// <summary>The place is sent to about a kilometre, which is as fine as a forecast is.</summary>
    public async Task<Forecast> ForecastAsync(Place place, bool isFahrenheit, CancellationToken cancel = default)
    {
        var units = isFahrenheit ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : "";
        using var answer = await AskAsync(string.Create(CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={place.Latitude:0.##}&longitude={place.Longitude:0.##}&current=temperature_2m,apparent_temperature,weather_code,is_day,wind_speed_10m&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=auto&forecast_days=5{units}"), cancel);
        return Read(answer, root =>
        {
            var (now, days) = (root.GetProperty("current"), root.GetProperty("daily"));
            return new Forecast(
                now.GetProperty("temperature_2m").GetDouble(), now.GetProperty("apparent_temperature").GetDouble(), now.GetProperty("wind_speed_10m").GetDouble(),
                now.GetProperty("weather_code").GetInt32(), now.GetProperty("is_day").GetInt32() == 1,
                [.. days.GetProperty("time").EnumerateArray().Select((day, i) => new DayForecast(
                    DateOnly.ParseExact(day.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    days.GetProperty("weather_code")[i].GetInt32(),
                    days.GetProperty("temperature_2m_max")[i].GetDouble(),
                    days.GetProperty("temperature_2m_min")[i].GetDouble(),
                    days.GetProperty("precipitation_probability_max")[i] is { ValueKind: JsonValueKind.Number } rain ? rain.GetInt32() : null))]);
        });
    }

    /// <summary>A symbol and words for the weather codes of the World Meteorological Organization.</summary>
    public static (string Symbol, string Words) Describe(int code, bool isDay = true) => code switch
    {
        0 => (isDay ? "☀" : "🌙", "Clear"),
        1 => (isDay ? "🌤" : "🌙", "Mostly clear"),
        2 => ("⛅", "Partly cloudy"),
        3 => ("☁", "Cloudy"),
        45 or 48 => ("🌫", "Fog"),
        >= 51 and <= 57 => ("🌦", "Drizzle"),
        >= 61 and <= 67 => ("🌧", "Rain"),
        >= 71 and <= 77 => ("🌨", "Snow"),
        >= 80 and <= 82 => ("🌧", "Showers"),
        85 or 86 => ("🌨", "Snow showers"),
        >= 95 and <= 99 => ("⛈", "Thunderstorm"),
        _ => ("☁", "Unknown"),
    };

    private async Task<JsonDocument> AskAsync(string address, CancellationToken cancel)
    {
        try
        {
            using var response = await http.GetAsync(address, cancel);
            if (!response.IsSuccessStatusCode)
                throw new WeatherException(response.StatusCode == HttpStatusCode.TooManyRequests ? "The weather service is busy. Deck tries again later." : "The weather service could not answer. Deck tries again later.");
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        }
        catch (Exception problem) when (problem is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            throw new WeatherException("The weather service could not be reached. Check the internet connection.", problem);
        }
        catch (JsonException problem)
        {
            throw new WeatherException("The weather service gave an answer that Deck does not understand.", problem);
        }
    }

    private static T Read<T>(JsonDocument answer, Func<JsonElement, T> read)
    {
        try
        {
            return read(answer.RootElement);
        }
        catch (Exception problem) when (problem is KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            throw new WeatherException("The weather service gave an answer that Deck does not understand.", problem);
        }
    }
}

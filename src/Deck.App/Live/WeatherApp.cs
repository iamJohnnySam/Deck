using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.Core.Apps;
using Deck.Core.Live;
using Deck.Core.Settings;

namespace Deck.App.Live;

/// <summary>Kept on this PC only, because it says where its user is.</summary>
public sealed record WeatherPlace
{
    public Place? Place { get; init; }
}

public sealed record DayRow(string Name, string Symbol, string Words, string High, string Low, string Rain);

/// <summary>The weather of one place. Nothing is asked of the internet until there is a place.</summary>
public sealed partial class WeatherApp : ObservableObject, IDeckApp, ILiveApp
{
    private const string AsWindows = "As Windows";
    private static readonly TimeSpan AfterFailure = TimeSpan.FromMinutes(5);

    /// <summary>An older forecast says too little about now.</summary>
    private static readonly TimeSpan Useful = TimeSpan.FromHours(3);

    private readonly OpenMeteo service;
    private readonly LiveSettings<WeatherPlace> saved;
    private readonly TimeProvider clock;
    private readonly AppSettings settings;
    private Forecast? forecast;
    private DateTimeOffset readAt;
    private DateTimeOffset askAt;
    private bool isAsking;

    public WeatherApp(OpenMeteo service, LiveSettings<WeatherPlace> saved, TimeProvider clock, Func<AppDescriptor, AppSettings> settings)
    {
        (this.service, this.saved, this.clock, this.settings) = (service, saved, clock, settings(Description));
        IsChoosing = saved.Current.Place is null;
        this.settings.Changed += key =>
        {
            if (key == "units")
                Forget();
        };
    }

    public static AppDescriptor Description { get; } = new("weather", "Weather", AppKind.BuiltIn, "\uE706", [new("refresh", "Look again")],
        [
            new("units", "Units", SettingType.Choice, SettingDefinition.Json(AsWindows), Choices: [AsWindows, "Celsius", "Fahrenheit"]),
            new("refresh", "Minutes between forecasts", SettingType.Number, SettingDefinition.Json(30), 15, 720),
        ]);

    public AppDescriptor Descriptor => Description;
    public string? PlaceName => saved.Current.Place?.Name;
    public bool HasPlace => saved.Current.Place is not null;
    public bool HasForecast => forecast is not null;

    [ObservableProperty]
    public partial string? Reading { get; private set; }

    [ObservableProperty]
    public partial string? Sign { get; private set; }

    [ObservableProperty]
    public partial string? InWords { get; private set; }

    [ObservableProperty]
    public partial string Words { get; private set; } = "";

    [ObservableProperty]
    public partial string Detail { get; private set; } = "";

    [ObservableProperty]
    public partial string Updated { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<DayRow> Days { get; private set; } = [];

    /// <summary>What is typed to look for a place.</summary>
    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<Place> Found { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsChoosing { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    private bool IsFahrenheit => settings.Get<string>("units") switch
    {
        "Celsius" => false,
        "Fahrenheit" => true,
        _ => RegionInfo.CurrentRegion.TwoLetterISORegionName is "US" or "LR" or "KY" or "BS" or "BZ" or "PW" or "FM" or "MH",
    };

    public object CreatePanel(AppSettings settings) => new WeatherPanel { DataContext = this };

    public void Invoke(string actionId)
    {
        if (actionId == "refresh")
            askAt = default;
    }

    /// <summary>Call once a second while the app is on. Asks for a forecast when it is time.</summary>
    public Task TickAsync()
    {
        var now = clock.GetUtcNow();
        if (forecast is not null && now - readAt > Useful)
            Show(null);
        return isAsking || saved.Current.Place is null || now < askAt ? Task.CompletedTask : AskAsync(saved.Current.Place);
    }

    private async Task AskAsync(Place place)
    {
        isAsking = true;
        var isFahrenheit = IsFahrenheit;
        try
        {
            var answer = await service.ForecastAsync(place, isFahrenheit);

            // Another place or unit may have been chosen meanwhile, and the next tick asks for that.
            if (place != saved.Current.Place || isFahrenheit != IsFahrenheit)
                return;
            (readAt, askAt, Error) = (clock.GetUtcNow(), clock.GetUtcNow().AddMinutes(settings.Get<double>("refresh")), null);
            Show(answer);
        }
        catch (WeatherException problem)
        {
            (Error, askAt) = (problem.Message, clock.GetUtcNow() + AfterFailure);
        }
        finally
        {
            isAsking = false;
        }
    }

    [RelayCommand]
    private async Task FindAsync()
    {
        if (string.IsNullOrWhiteSpace(Search))
            return;
        (Error, Found) = (null, []);
        try
        {
            Found = await service.FindAsync(Search, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
            if (Found.Count == 0)
                Error = "No place with that name was found.";
        }
        catch (WeatherException problem)
        {
            Error = problem.Message;
        }
    }

    [RelayCommand]
    private void Choose(Place place)
    {
        saved.Update(s => s with { Place = place });
        (Search, Found, Error, IsChoosing) = ("", [], null, false);
        Forget();
    }

    [RelayCommand]
    private void Change() => IsChoosing = !IsChoosing || !HasPlace;

    /// <summary>Takes the place away, after which nothing is asked of the internet any more.</summary>
    [RelayCommand]
    private void RemovePlace()
    {
        saved.Update(s => s with { Place = null });
        (IsChoosing, Error) = (true, null);
        Forget();
    }

    private void Forget()
    {
        askAt = default;
        Show(null);
        OnPropertyChanged(nameof(PlaceName));
        OnPropertyChanged(nameof(HasPlace));
    }

    private void Show(Forecast? next)
    {
        forecast = next;
        if (next is null)
        {
            (Reading, Sign, InWords, Words, Detail, Updated, Days) = (null, null, null, "", "", "", []);
        }
        else
        {
            var (symbol, words) = OpenMeteo.Describe(next.Code, next.IsDay);
            (Reading, Sign, Words) = (Degrees(next.Now), symbol, words);
            InWords = $"{Reading}, {words.ToLowerInvariant()}, {PlaceName}";
            Detail = $"Feels like {Degrees(next.FeelsLike)}. Wind {next.Wind:0} {(IsFahrenheit ? "mph" : "km/h")}.";
            Updated = $"At {clock.GetLocalNow():t}";
            Days = [.. next.Days.Select((d, i) =>
            {
                var (mark, text) = OpenMeteo.Describe(d.Code);
                return new DayRow(i == 0 ? "Today" : d.Date.ToString("ddd", CultureInfo.CurrentCulture), mark, text, Degrees(d.High), Degrees(d.Low), d.RainChance is { } rain ? $"{rain}%" : "");
            })];
        }

        OnPropertyChanged(nameof(HasForecast));
    }

    /// <summary>Without the sign that rounding leaves on a zero.</summary>
    private static string Degrees(double value) => $"{Math.Round(value) + 0.0:0}°".Replace("-0°", "0°");
}

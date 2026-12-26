using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.Core.Apps;
using Deck.Core.Live;

namespace Deck.App.Live;

public sealed record DayCell(DateOnly Date, bool IsThisMonth, bool IsToday)
{
    public int Number => Date.Day;
    public string Name => Date.ToString("D", CultureInfo.CurrentCulture);
}

/// <summary>The time on the bar, and a month to look through.</summary>
public sealed partial class ClockApp : ObservableObject, IDeckApp, ILiveApp
{
    private const string AsWindows = "As Windows";
    private readonly TimeProvider clock;
    private readonly AppSettings settings;
    private DateOnly today;

    /// <summary>The first day of the month in the panel.</summary>
    private DateOnly shown;

    public ClockApp(TimeProvider clock, Func<AppDescriptor, AppSettings> settings)
    {
        (this.clock, this.settings) = (clock, settings(Description));
        Tick();
        this.settings.Changed += _ =>
        {
            Tick();
            ShowMonth();
        };
    }

    public static AppDescriptor Description { get; } = new("clock", "Clock and calendar", AppKind.BuiltIn, "\uE823", [],
        [
            new("hours", "Hours", SettingType.Choice, SettingDefinition.Json(AsWindows), Choices: [AsWindows, "24 hours", "12 hours"]),
            new("date", "Show the date on the bar", SettingType.Toggle, SettingDefinition.Json(true)),
            new("week", "First day of the week", SettingType.Choice, SettingDefinition.Json(AsWindows), Choices: [AsWindows, "Monday", "Sunday", "Saturday"]),
        ]);

    public AppDescriptor Descriptor => Description;

    [ObservableProperty]
    public partial string? Reading { get; private set; }

    [ObservableProperty]
    public partial string? Sign { get; private set; }

    [ObservableProperty]
    public partial string? InWords { get; private set; }

    /// <summary>The time in the panel, with AM or PM where it is used.</summary>
    [ObservableProperty]
    public partial string Time { get; private set; } = "";

    [ObservableProperty]
    public partial string Date { get; private set; } = "";

    [ObservableProperty]
    public partial string MonthName { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<DayCell> Days { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> WeekDays { get; private set; } = [];

    private bool IsTwelve => settings.Get<string>("hours") switch
    {
        "24 hours" => false,
        "12 hours" => true,
        _ => CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('t'),
    };

    private DayOfWeek FirstDay => Enum.TryParse<DayOfWeek>(settings.Get<string>("week"), out var day) ? day : CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

    public object CreatePanel(AppSettings settings) => new ClockPanel { DataContext = this };

    public void Invoke(string actionId)
    {
    }

    /// <summary>Call once a second.</summary>
    public void Tick()
    {
        var now = clock.GetLocalNow().DateTime;
        Reading = now.ToString(IsTwelve ? "h:mm" : "HH:mm", CultureInfo.CurrentCulture);
        Time = now.ToString(IsTwelve ? "h:mm tt" : "HH:mm", CultureInfo.CurrentCulture).Trim();
        Sign = settings.Get<bool>("date") ? now.ToString("ddd d", CultureInfo.CurrentCulture) : null;
        Date = now.ToString("D", CultureInfo.CurrentCulture);
        InWords = $"{Time}, {Date}";
        if (today == DateOnly.FromDateTime(now))
            return;

        // Midnight moves the calendar on, unless another month is being looked at.
        var wasThisMonth = shown == default || shown == today.AddDays(1 - today.Day);
        today = DateOnly.FromDateTime(now);
        if (wasThisMonth)
            shown = today.AddDays(1 - today.Day);
        ShowMonth();
    }

    [RelayCommand]
    private void Previous() => Move(-1);

    [RelayCommand]
    private void Next() => Move(1);

    [RelayCommand]
    private void Today()
    {
        shown = today.AddDays(1 - today.Day);
        ShowMonth();
    }

    private void Move(int months)
    {
        var year = shown.Year + (shown.Month + months < 1 ? -1 : shown.Month + months > 12 ? 1 : 0);
        if (year is < 1 or > 9999)
            return;
        shown = shown.AddMonths(months);
        ShowMonth();
    }

    private void ShowMonth()
    {
        var names = CultureInfo.CurrentCulture.DateTimeFormat;
        MonthName = shown.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        WeekDays = [.. Enumerable.Range(0, 7).Select(i => names.AbbreviatedDayNames[((int)FirstDay + i) % 7])];
        Days = [.. Month.Days(shown.Year, shown.Month, FirstDay).Select(d => new DayCell(d, d.Month == shown.Month, d == today))];
    }
}

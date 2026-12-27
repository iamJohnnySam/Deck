using Deck.Core.Apps;

namespace Deck.Modules.Tests;

/// <summary>The tools' settings as Deck had them built in, so that everyone's settings carry over to the modules.</summary>
public class ModuleManifestTests
{
    private static readonly (string App, string Key, string Label, SettingType Type, string Default, double? Min, double? Max, string? Choices, bool Local)[] Before =
    [
        ("auto-clicker", "every", "Time between clicks (ms)", SettingType.Number, "100", 10d, 86400000d, null, false),
        ("auto-clicker", "button", "Button", SettingType.Choice, "\"Left\"", null, null, "Left|Right|Middle", false),
        ("auto-clicker", "clicks", "Click", SettingType.Choice, "\"Once\"", null, null, "Once|Twice", false),
        ("auto-clicker", "count", "Stop after this many (0 for never)", SettingType.Number, "0", 0d, 1000000d, null, false),
        ("auto-clicker", "place", "Where", SettingType.Choice, "\"At the pointer\"", null, null, "At the pointer|At a fixed point", true),
        ("auto-clicker", "point", "Fixed point (x, y)", SettingType.Text, "\"\"", null, null, null, true),
        ("auto-clicker", "delay", "Countdown before starting (seconds)", SettingType.Number, "3", 1d, 60d, null, false),
        ("auto-clicker", "mark", "Show a mark on screen while running", SettingType.Toggle, "true", null, null, null, false),
        ("mouse-mover", "waiting", "Wait", SettingType.Choice, "\"The same each time\"", null, null, "The same each time|Random", false),
        ("mouse-mover", "wait", "Move after no use for (seconds)", SettingType.Number, "60", 1d, 86400d, null, false),
        ("mouse-mover", "longest", "Longest random wait (seconds)", SettingType.Number, "120", 1d, 86400d, null, false),
        ("mouse-mover", "movement", "Movement", SettingType.Choice, "\"Side to side\"", null, null, "Side to side|Up and down|Square|Circle|Random|Without visible movement", false),
        ("mouse-mover", "distance", "Distance (pixels)", SettingType.Number, "10", 1d, 500d, null, false),
        ("mouse-mover", "speed", "Speed", SettingType.Choice, "\"Normal\"", null, null, "Slow|Normal|Fast", false),
        ("mouse-mover", "after", "After each move", SettingType.Choice, "\"Nothing\"", null, null, "Nothing|Click|Scroll", false),
        ("mouse-mover", "monday", "Run on Monday", SettingType.Toggle, "true", null, null, null, false),
        ("mouse-mover", "tuesday", "Run on Tuesday", SettingType.Toggle, "true", null, null, null, false),
        ("mouse-mover", "wednesday", "Run on Wednesday", SettingType.Toggle, "true", null, null, null, false),
        ("mouse-mover", "thursday", "Run on Thursday", SettingType.Toggle, "true", null, null, null, false),
        ("mouse-mover", "friday", "Run on Friday", SettingType.Toggle, "true", null, null, null, false),
        ("mouse-mover", "saturday", "Run on Saturday", SettingType.Toggle, "true", null, null, null, false),
        ("mouse-mover", "sunday", "Run on Sunday", SettingType.Toggle, "true", null, null, null, false),
        ("mouse-mover", "from", "Run from", SettingType.Choice, "\"00:00\"", null, null, "00:00|00:30|01:00|01:30|02:00|02:30|03:00|03:30|04:00|04:30|05:00|05:30|06:00|06:30|07:00|07:30|08:00|08:30|09:00|09:30|10:00|10:30|11:00|11:30|12:00|12:30|13:00|13:30|14:00|14:30|15:00|15:30|16:00|16:30|17:00|17:30|18:00|18:30|19:00|19:30|20:00|20:30|21:00|21:30|22:00|22:30|23:00|23:30", false),
        ("mouse-mover", "until", "Run until (the same time means all day)", SettingType.Choice, "\"00:00\"", null, null, "00:00|00:30|01:00|01:30|02:00|02:30|03:00|03:30|04:00|04:30|05:00|05:30|06:00|06:30|07:00|07:30|08:00|08:30|09:00|09:30|10:00|10:30|11:00|11:30|12:00|12:30|13:00|13:30|14:00|14:30|15:00|15:30|16:00|16:30|17:00|17:30|18:00|18:30|19:00|19:30|20:00|20:30|21:00|21:30|22:00|22:30|23:00|23:30", false),
        ("mouse-mover", "battery", "Pause while on battery", SettingType.Toggle, "true", null, null, null, false),
        ("mouse-mover", "startWithDeck", "Start when Deck starts", SettingType.Toggle, "false", null, null, null, true),
        ("mouse-mover", "startAfterUnlock", "Start again when Windows is unlocked", SettingType.Toggle, "false", null, null, null, true),
        ("mouse-mover", "mark", "Show a mark on screen while running", SettingType.Toggle, "true", null, null, null, false),
    ];

    [Theory]
    [InlineData("auto-clicker")]
    [InlineData("mouse-mover")]
    public void The_settings_Deck_had_are_still_there(string id)
    {
        // A module may have gained settings since.
        var settings = ModuleDescriptor.Of(id).Settings
            .Where(s => Before.Any(b => b.App == id && b.Key == s.Key))
            .Select(s => (id, s.Key, s.Label, s.Type, s.Default.GetRawText(), s.Min, s.Max, s.Choices is null ? null : string.Join("|", s.Choices), s.Local));
        Assert.Equal(Before.Where(b => b.App == id), settings);
    }

    [Fact]
    public void Pausing_the_clicker_is_off_until_chosen()
    {
        var settings = ModuleDescriptor.Of("auto-clicker").Settings;
        Assert.Equal("false", settings.Single(s => s.Key == "pauseOnMove").Default.GetRawText());
        Assert.Equal((SettingType.Number, "1", 0.1, 60), settings.Where(s => s.Key == "still").Select(s => (s.Type, s.Default.GetRawText(), s.Min!.Value, s.Max!.Value)).Single());
    }

    [Theory]
    [InlineData("auto-clicker", "Auto clicker", "Start clicking", "Stop clicking")]
    [InlineData("mouse-mover", "Mouse mover", "Start moving", "Stop moving")]
    public void Name_and_actions_stay(string id, string name, string start, string stop)
    {
        var app = ModuleDescriptor.Of(id);
        Assert.Equal((AppKind.Module, name), (app.Kind, app.Name));
        Assert.Equal([new AppAction("start", start), new AppAction("stop", stop)], app.Actions);
    }
}

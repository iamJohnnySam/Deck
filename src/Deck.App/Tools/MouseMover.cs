using System.Globalization;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Tools;

namespace Deck.App.Tools;

/// <summary>Moves the pointer a little and back while nobody uses the PC.</summary>
public sealed class MouseMover(ToolServices services) : Tool(Describe(), services)
{
    private static readonly string[] Times = [.. Enumerable.Range(0, 48).Select(i => $"{i / 2:00}:{i % 2 * 30:00}")];

    private static AppDescriptor Describe() => new("mouse-mover", "Mouse mover", AppKind.BuiltIn, "\uE7C2",
        [new("start", "Start moving"), new("stop", "Stop moving")],
        [
            new("waiting", "Wait", SettingType.Choice, SettingDefinition.Json("The same each time"), Choices: ["The same each time", "Random"]),
            new("wait", "Move after no use for (seconds)", SettingType.Number, SettingDefinition.Json(60), 1, 86_400),
            new("longest", "Longest random wait (seconds)", SettingType.Number, SettingDefinition.Json(120), 1, 86_400),
            new("movement", "Movement", SettingType.Choice, SettingDefinition.Json("Side to side"),
                Choices: ["Side to side", "Up and down", "Square", "Circle", "Random", "Without visible movement"]),
            new("distance", "Distance (pixels)", SettingType.Number, SettingDefinition.Json(10), 1, 500),
            new("speed", "Speed", SettingType.Choice, SettingDefinition.Json("Normal"), Choices: ["Slow", "Normal", "Fast"]),
            new("after", "After each move", SettingType.Choice, SettingDefinition.Json("Nothing"), Choices: ["Nothing", "Click", "Scroll"]),
            .. Enum.GetValues<DayOfWeek>().OrderBy(d => ((int)d + 6) % 7)
                .Select(d => new SettingDefinition(d.ToString().ToLowerInvariant(), $"Run on {d}", SettingType.Toggle, SettingDefinition.Json(true))),
            new("from", "Run from", SettingType.Choice, SettingDefinition.Json("00:00"), Choices: Times),
            new("until", "Run until (the same time means all day)", SettingType.Choice, SettingDefinition.Json("00:00"), Choices: Times),
            new("battery", "Pause while on battery", SettingType.Toggle, SettingDefinition.Json(true)),
            new("startWithDeck", "Start when Deck starts", SettingType.Toggle, SettingDefinition.Json(false), Local: true),
            new("startAfterUnlock", "Start again when Windows is unlocked", SettingType.Toggle, SettingDefinition.Json(false), Local: true),
            new("mark", "Show a mark on screen while running", SettingType.Toggle, SettingDefinition.Json(true)),
        ]);

    private readonly Random random = new();
    private TimeSpan wait;
    private TimeSpan lastMove;
    private PixelPoint origin;
    private IReadOnlyList<PixelPoint> path = [];
    private int step;
    private string? problem;
    private bool returnsAfterUnlock;

    public override IReadOnlyList<string> MainSettings { get; } = ["wait", "movement", "distance"];
    public override string StartText => "Start";
    public override bool ReadsSettingsWhileRunning => true;
    public bool StartsWithDeck => Settings.Get<bool>("startWithDeck");

    public override void Locked()
    {
        returnsAfterUnlock |= IsRunning;
        base.Locked();
    }

    public override void Unlocked()
    {
        if (returnsAfterUnlock && Settings.Get<bool>("startAfterUnlock"))
            Start();
        returnsAfterUnlock = false;
    }

    protected override string? Prepare() => null;

    protected override void Begin()
    {
        problem = null;
        Rest();
        Wait();
    }

    /// <summary>Waits for the next time, counted from now or from the last use of the PC.</summary>
    private void Rest()
    {
        lastMove = Now;
        var shortest = Settings.Get<double>("wait");
        var longest = Settings.Get<string>("waiting") == "Random" ? Settings.Get<double>("longest") : shortest;
        wait = TimeSpan.FromSeconds(shortest + random.NextDouble() * (longest - shortest));
        Every(TimeSpan.FromMilliseconds(250), Wait);
    }

    private void Wait()
    {
        if (Settings.Get<bool>("battery") && Mouse.OnBattery)
        {
            Status = "Paused while on battery.";
            return;
        }

        if (!Hours().Includes(LocalTime))
        {
            Status = "Paused outside its days and hours.";
            return;
        }

        var lastUse = Now - Mouse.IdleFor;
        var left = (lastUse > lastMove ? lastUse : lastMove) + wait - Now;
        if (left > TimeSpan.Zero || Mouse.AnyButtonDown)
        {
            Status = problem ?? $"Next move in {InWords(left)}, if the PC is not used.";
            return;
        }

        Move();
    }

    private void Move()
    {
        problem = null;
        if (Settings.Get<string>("movement") == "Without visible movement")
        {
            if (!Mouse.Nudge())
                problem = Refused;
            Finish();
            return;
        }

        origin = Mouse.Position;
        if (MonitorAt(origin) is not { } monitor)
        {
            Rest();
            return;
        }

        path = MovePath.Points(Pattern(), (int)Settings.Get<double>("distance"), origin, monitor.Bounds,
            Settings.Get<string>("speed") switch { "Slow" => 1, "Fast" => 16, _ => 4 }, random);
        step = 0;
        Status = "Moving.";
        Every(TimeSpan.FromMilliseconds(10), Step);
        Step();
    }

    private void Step()
    {
        // The pointer is only where it was left if the user has not taken hold of it.
        if (step > 0 && !IsNear(Mouse.Position, path[step - 1]))
        {
            if (step == 1 && Mouse.Position == origin)
                problem = Refused;
            Rest();
            return;
        }

        if (Mouse.AnyButtonDown)
        {
            Rest();
            return;
        }

        if (step == path.Count)
        {
            Finish();
            return;
        }

        if (!Mouse.MoveTo(path[step++]))
        {
            problem = Refused;
            Rest();
        }
    }

    private void Finish()
    {
        if (problem is null && Settings.Get<string>("after") is not "Nothing" and var extra && Mouse.TargetAt(Mouse.Position) == ClickTarget.Normal)
        {
            if (extra == "Click")
                Mouse.Click(MouseButton.Left, false, null);
            else
                Mouse.Scroll();
        }

        Rest();
    }

    private const string Refused = "Windows did not let Deck move the pointer. This happens while a program running as administrator is in front.";

    private static bool IsNear(PixelPoint a, PixelPoint b) => Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Y - b.Y) <= 1;

    private MovePattern Pattern() => Settings.Get<string>("movement") switch
    {
        "Up and down" => MovePattern.UpAndDown,
        "Square" => MovePattern.Square,
        "Circle" => MovePattern.Circle,
        "Random" => MovePattern.Random,
        _ => MovePattern.SideToSide,
    };

    private ActiveHours Hours() => new(
        Enum.GetValues<DayOfWeek>().Where(d => Settings.Get<bool>(d.ToString().ToLowerInvariant())).ToHashSet(),
        TimeSpan.Parse(Settings.Get<string>("from"), CultureInfo.InvariantCulture),
        TimeSpan.Parse(Settings.Get<string>("until"), CultureInfo.InvariantCulture));
}

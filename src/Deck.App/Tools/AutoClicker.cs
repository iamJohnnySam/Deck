using System.Globalization;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Tools;

namespace Deck.App.Tools;

/// <summary>Clicks at a steady pace, where the pointer is or at a fixed point.</summary>
public sealed class AutoClicker(ToolServices services) : Tool(Describe(), services)
{
    private const string FixedPoint = "At a fixed point";
    private ClickPlan? plan;
    private ClickRun? run;
    private bool isCountingDown;

    private static AppDescriptor Describe() => new("auto-clicker", "Auto clicker", AppKind.BuiltIn, "\uE962",
        [new("start", "Start clicking"), new("stop", "Stop clicking")],
        [
            new("every", "Time between clicks (ms)", SettingType.Number, SettingDefinition.Json(100), 10, 86_400_000),
            new("button", "Button", SettingType.Choice, SettingDefinition.Json("Left"), Choices: ["Left", "Right", "Middle"]),
            new("clicks", "Click", SettingType.Choice, SettingDefinition.Json("Once"), Choices: ["Once", "Twice"]),
            new("count", "Stop after this many (0 for never)", SettingType.Number, SettingDefinition.Json(0), 0, 1_000_000),
            new("place", "Where", SettingType.Choice, SettingDefinition.Json("At the pointer"), Choices: ["At the pointer", "At a fixed point"], Local: true),
            new("point", "Fixed point (x, y)", SettingType.Text, SettingDefinition.Json(""), Local: true),
            new("delay", "Countdown before starting (seconds)", SettingType.Number, SettingDefinition.Json(3), 1, 60),
            new("mark", "Show a mark on screen while running", SettingType.Toggle, SettingDefinition.Json(true)),
        ]);

    public override IReadOnlyList<string> MainSettings { get; } = ["every", "button", "clicks", "count", "place"];
    public override string StartText => $"Start ({Delay.TotalSeconds:0.#} s)";
    public override bool ReadsSettingsWhileRunning => false;

    public override ToolAction? SecondAction => new("Choose the fixed point", PickPoint);

    /// <summary>Uses the place the pointer is at when the countdown ends.</summary>
    public void PickPoint()
    {
        if (IsRunning)
            return;
        var at = Now + Delay;
        Every(TimeSpan.FromMilliseconds(50), () =>
        {
            if (Now < at)
            {
                Status = $"Move the pointer to the point. Choosing it in {InWords(at - Now)}.";
                return;
            }

            StopTicking();
            var point = Mouse.Position;
            Settings.TrySet("point", SettingDefinition.Json(string.Create(CultureInfo.InvariantCulture, $"{point.X}, {point.Y}")), out _);
            Settings.TrySet("place", SettingDefinition.Json(FixedPoint), out _);
            Status = $"The point is {point.X}, {point.Y}.";
        });
    }

    protected override string? Prepare()
    {
        PixelPoint? at = null;
        if (Settings.Get<string>("place") == FixedPoint)
        {
            at = Parse(Settings.Get<string>("point"));
            if (at is not { } point)
                return "Choose the point to click first.";
            if (MonitorAt(point) is null)
                return PointIsGone;
        }

        plan = new(
            Enum.Parse<MouseButton>(Settings.Get<string>("button")),
            Settings.Get<string>("clicks") == "Twice",
            TimeSpan.FromMilliseconds(Settings.Get<double>("every")),
            (int)Math.Ceiling(Settings.Get<double>("count")),
            at);
        return null;
    }

    protected override void Begin()
    {
        var firstAt = Now + Delay;
        run = new(plan!, firstAt);
        isCountingDown = true;
        // Often enough to keep the pace, and to count down smoothly.
        Every(TimeSpan.FromMilliseconds(plan!.Every.TotalMilliseconds < 200 ? 5 : 25), Tick);
        Status = $"Starting in {InWords(Delay)}.";
    }

    private const string PointIsGone = "The chosen point is not on a screen. Choose it again.";

    private TimeSpan Delay => TimeSpan.FromSeconds(Settings.Get<double>("delay"));

    private void Tick()
    {
        if (!run!.IsDue(Now))
        {
            if (isCountingDown)
                Status = $"Starting in {InWords(run.NextAt - Now)}.";
            return;
        }

        isCountingDown = false;
        if (run.Plan.At is { } point && MonitorAt(point) is null)
        {
            Stop(PointIsGone);
            return;
        }

        var waiting = Mouse.AnyButtonDown ? "Waiting while a mouse button is held."
            : Mouse.TargetAt(run.Plan.At ?? Mouse.Position) switch
            {
                ClickTarget.Deck => "Waiting while the pointer is over Deck.",
                ClickTarget.Protected => "Waiting: Windows does not let Deck click in a program running as administrator.",
                _ => Mouse.Click(run.Plan.Button, run.Plan.Twice, run.Plan.At) ? null : "Waiting: Windows is not accepting clicks right now.",
            };
        run.Took(Now, waiting is null);
        if (run.IsFinished)
            Stop($"Finished after {run.Done}.");
        else
            Status = waiting ?? $"Clicking. {run.Done} so far.";
    }

    private static PixelPoint? Parse(string text) =>
        text.Split(',') is [var x, var y]
        && int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var left)
        && int.TryParse(y, NumberStyles.Integer, CultureInfo.InvariantCulture, out var top) ? new(left, top) : null;
}

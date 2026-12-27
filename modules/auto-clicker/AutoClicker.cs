using System.Globalization;
using Deck.App.Tools;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Tools;

namespace Deck.Modules.AutoClicker;

/// <summary>Clicks at a steady pace, where the pointer is or at a fixed point.</summary>
/// <remarks>Its name, actions and settings are in deck.json; the glyph stays the one it had when it was built in.</remarks>
public sealed class AutoClicker(AppDescriptor descriptor, ToolServices services) : Tool(descriptor with { Icon = "\uE962" }, services)
{
    private const string FixedPoint = "At a fixed point";
    private ClickPlan? plan;
    private ClickRun? run;
    private MouseStill? still;
    private bool isCountingDown;

    public override IReadOnlyList<string> MainSettings { get; } = ["every", "button", "clicks", "count", "place", "pauseOnMove"];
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
        still = Settings.Get<bool>("pauseOnMove") ? new(Mouse.Position, TimeSpan.FromSeconds(Settings.Get<double>("still"))) : null;
        isCountingDown = true;
        // Often enough to keep the pace, and to count down smoothly.
        Every(TimeSpan.FromMilliseconds(plan!.Every.TotalMilliseconds < 200 ? 5 : 25), Tick);
        Status = $"Starting in {InWords(Delay)}.";
    }

    private const string PointIsGone = "The chosen point is not on a screen. Choose it again.";

    private TimeSpan Delay => TimeSpan.FromSeconds(Settings.Get<double>("delay"));

    private void Tick()
    {
        // Looked at every time, not only when a click is due, so that no movement in between is missed.
        var isMoving = still?.IsMoving(Mouse.Position, run!.Plan.At, Now) ?? false;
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
            : isMoving ? "Paused while the mouse moves."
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

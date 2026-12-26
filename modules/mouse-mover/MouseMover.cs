using System.Globalization;
using Deck.App.Tools;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Tools;

namespace Deck.Modules.MouseMover;

/// <summary>Moves the pointer a little and back while nobody uses the PC.</summary>
/// <remarks>Its name, actions and settings are in deck.json; the glyph stays the one it had when it was built in.</remarks>
public sealed class MouseMover(AppDescriptor descriptor, ToolServices services) : Tool(descriptor with { Icon = "\uE7C2" }, services)
{
    private readonly Random random = new();
    private double share;
    private TimeSpan sentAt;
    private int drifted;
    private TimeSpan lastMove;
    private PixelPoint origin;
    private IReadOnlyList<PixelPoint> path = [];
    private int step;
    private string? problem;
    private bool returnsAfterUnlock;

    public override IReadOnlyList<string> MainSettings { get; } = ["wait", "movement", "distance"];
    public override string StartText => "Start";
    public override bool ReadsSettingsWhileRunning => true;
    public override bool StartsWithDeck => Settings.Get<bool>("startWithDeck");

    public override void Locked()
    {
        var returns = returnsAfterUnlock || IsRunning;
        base.Locked();
        returnsAfterUnlock = returns;
    }

    public override void Stop(string why = "Stopped.")
    {
        returnsAfterUnlock = false;
        base.Stop(why);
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
        returnsAfterUnlock = false;
        Rest();
        Wait();
    }

    /// <summary>Waits for the next time, counted from now or from the last use of the PC.</summary>
    private void Rest()
    {
        lastMove = Now;
        share = random.NextDouble();
        Every(TimeSpan.FromMilliseconds(250), Wait);
    }

    /// <summary>Follows the settings while waiting. Only its random share is fixed for each wait.</summary>
    private TimeSpan Length()
    {
        var shortest = Settings.Get<double>("wait");
        var longest = Settings.Get<string>("waiting") == "Random" ? Settings.Get<double>("longest") : shortest;
        return TimeSpan.FromSeconds(shortest + share * (longest - shortest));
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
        var left = (lastUse > lastMove ? lastUse : lastMove) + Length() - Now;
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
        origin = Mouse.Position;
        (step, drifted, sentAt) = (0, 0, Now);
        if (Settings.Get<string>("movement") == "Without visible movement")
        {
            path = [];
            if (Mouse.Nudge())
            {
                Every(TimeSpan.FromMilliseconds(10), Step);
                return;
            }

            problem = Refused;
            Rest();
            return;
        }

        if (MonitorAt(origin) is not { } monitor)
        {
            Rest();
            return;
        }

        path = MovePath.Points(Pattern(), (int)Settings.Get<double>("distance"), origin, monitor.Bounds,
            Settings.Get<string>("speed") switch { "Slow" => 1, "Fast" => 16, _ => 4 }, random);
        Status = "Moving.";
        Every(TimeSpan.FromMilliseconds(10), Step);
        Step();
    }

    private void Step()
    {
        // The pointer is only where it was left if the user has not taken hold of it.
        // One pixel off can be rounding, but not again and again.
        var expected = step > 0 ? path[step - 1] : origin;
        var position = Mouse.Position;
        if (position != expected && (++drifted >= 3 || !IsNear(position, expected)))
        {
            if (position == origin)
                problem = Refused;
            Rest();
            return;
        }

        if (Mouse.AnyButtonDown || Mouse.AnyKeyDown)
        {
            Rest();
            return;
        }

        if (step == path.Count)
        {
            if (Now - sentAt >= Settle)
                Finish();
            return;
        }

        sentAt = Now;
        if (!Mouse.MoveTo(path[step++]))
        {
            problem = Refused;
            Rest();
        }
    }

    private void Finish()
    {
        // Anything later than Deck's own last move came from the user.
        var isUnused = Now - Mouse.IdleFor <= sentAt + ClockStep;
        if (isUnused && Settings.Get<string>("after") is not "Nothing" and var extra && Mouse.TargetAt(Mouse.Position) == ClickTarget.Normal)
        {
            if (extra == "Click")
                Mouse.Click(MouseButton.Left, false, null);
            else
                Mouse.Scroll();
        }

        Rest();
    }

    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250);

    /// <summary>Windows notes the time of input only to about 16 ms.</summary>
    private static readonly TimeSpan ClockStep = TimeSpan.FromMilliseconds(50);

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

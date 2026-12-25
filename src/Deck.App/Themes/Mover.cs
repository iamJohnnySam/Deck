using System.Diagnostics;
using System.Windows.Media;
using Deck.Core.Motion;

namespace Deck.App.Themes;

/// <summary>Moves things once per picture the screen shows, and does nothing at all while nothing moves.</summary>
public static class Mover
{
    private static readonly long Start = Stopwatch.GetTimestamp();
    private static readonly List<MovingNumber> Active = [];

    /// <summary>The springs in use, from the user's choices.</summary>
    public static MotionChoice Choice { get; set; }

    public static TimeSpan Now => Stopwatch.GetElapsedTime(Start);
    public static bool IsBusy => Active.Count > 0;

    internal static void Add(MovingNumber number)
    {
        if (Active.Contains(number))
            return;
        Active.Add(number);
        if (Active.Count == 1)
            CompositionTarget.Rendering += OnRendering;
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        var now = Now;
        foreach (var number in Active.ToArray())
            if (!number.Step(now))
                Active.Remove(number);
        if (Active.Count == 0)
            CompositionTarget.Rendering -= OnRendering;
    }
}

/// <summary>A number on a spring that is handed to the screen as it changes.</summary>
public sealed class MovingNumber(double value, Action<double> show)
{
    private readonly SpringValue spring = new(value);
    private Action? arrived;

    public double Target => spring.Target;

    /// <summary>What was last handed to the screen.</summary>
    public double Shown { get; private set; } = value;

    /// <summary>Heads for a target from wherever it is. What an earlier, unfinished movement would have done on arrival is forgotten.</summary>
    public void Go(double target, Spring? with, Action? then = null, TimeSpan delay = default)
    {
        spring.Go(target, with, Mover.Now, delay);
        Begin(then);
    }

    public void Push(double speed, Spring? with)
    {
        spring.Push(speed, with, Mover.Now);
        Begin(arrived);
    }

    public void Put(double value)
    {
        spring.Set(value);
        arrived = null;
        Display(value);
    }

    /// <summary>Returns false once it has arrived.</summary>
    internal bool Step(TimeSpan now)
    {
        Display(spring.At(now));
        if (spring.IsMoving)
            return true;
        var then = arrived;
        arrived = null;
        then?.Invoke();
        return spring.IsMoving;
    }

    private void Display(double value)
    {
        Shown = value;
        show(value);
    }

    private void Begin(Action? then)
    {
        arrived = then;
        if (spring.IsMoving)
            Mover.Add(this);
        else
            Step(Mover.Now);
    }
}

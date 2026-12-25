namespace Deck.Core.Motion;

/// <summary>A spring that pulls towards its target. Damping of 1 or more never passes it; less than 1 swings.</summary>
public readonly record struct Spring(double Frequency, double Damping)
{
    /// <summary>Offset from the target and speed after a number of seconds: the exact solution of a damped oscillator.</summary>
    public (double Offset, double Speed) After(double offset, double speed, double seconds)
    {
        var decay = Damping * Frequency;
        if (Math.Abs(Damping - 1) < 0.001)
        {
            var push = speed + Frequency * offset;
            var fade = Math.Exp(-Frequency * seconds);
            return ((offset + push * seconds) * fade, (speed - Frequency * push * seconds) * fade);
        }

        if (Damping < 1)
        {
            var swing = Frequency * Math.Sqrt(1 - Damping * Damping);
            var side = (speed + decay * offset) / swing;
            var (sin, cos) = Math.SinCos(swing * seconds);
            var fade = Math.Exp(-decay * seconds);
            return (fade * (offset * cos + side * sin), fade * ((side * swing - decay * offset) * cos - (offset * swing + decay * side) * sin));
        }

        var spread = Frequency * Math.Sqrt(Damping * Damping - 1);
        var (slow, fast) = (spread - decay, -spread - decay);
        var fastPart = (speed - slow * offset) / (fast - slow);
        var slowPart = offset - fastPart;
        var (a, b) = (slowPart * Math.Exp(slow * seconds), fastPart * Math.Exp(fast * seconds));
        return (a + b, slow * a + fast * b);
    }
}

/// <summary>One number that moves on a spring and can be sent elsewhere at any moment without a jump.</summary>
public sealed class SpringValue(double value)
{
    private const double Close = 0.0005;

    private Spring spring;
    private TimeSpan started;
    private double fromOffset;
    private double fromSpeed;
    private double size = 1;

    public double Target { get; private set; } = value;
    public bool IsMoving { get; private set; }

    public double At(TimeSpan now) => Target + State(now).Offset;

    /// <summary>Heads for a target from where it is now, at the speed it has now. Without a spring it is there at once.</summary>
    public void Go(double target, Spring? spring, TimeSpan now, TimeSpan delay = default)
    {
        var (offset, speed) = State(now);
        Start(target, offset + Target - target, speed, spring, now + delay);
    }

    /// <summary>Gives it a speed, to swing out and come back.</summary>
    public void Push(double speed, Spring? spring, TimeSpan now)
    {
        var (offset, current) = State(now);
        Start(Target, offset, current + speed, spring, now);
    }

    public void Set(double value) => (Target, IsMoving) = (value, false);

    private void Start(double target, double offset, double speed, Spring? next, TimeSpan at)
    {
        Target = target;
        if (next is null || (Math.Abs(offset) < 1e-6 && Math.Abs(speed) < 1e-6))
        {
            IsMoving = false;
            return;
        }

        (spring, fromOffset, fromSpeed, started, IsMoving) = (next.Value, offset, speed, at, true);
        size = Math.Abs(offset) + Math.Abs(speed) / spring.Frequency;
    }

    private (double Offset, double Speed) State(TimeSpan now)
    {
        if (!IsMoving)
            return (0, 0);
        var seconds = (now - started).TotalSeconds;
        if (seconds <= 0)
            return (fromOffset, seconds < 0 ? 0 : fromSpeed);

        var state = spring.After(fromOffset, fromSpeed, seconds);
        if (Math.Abs(state.Offset) + Math.Abs(state.Speed) / spring.Frequency > size * Close)
            return state;
        IsMoving = false;
        return (0, 0);
    }
}

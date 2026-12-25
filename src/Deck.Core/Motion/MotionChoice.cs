namespace Deck.Core.Motion;

public enum MotionFeel { Springy, Calm }

public enum MotionSpeed { Relaxed, Normal, Snappy }

/// <summary>Every spring Deck uses, made from the user's choices. They are null when nothing should move.</summary>
public readonly record struct MotionChoice(MotionFeel Feel, MotionSpeed Speed, bool IsOn)
{
    /// <summary>Islands coming in from the edge.</summary>
    public Spring? Arrive => Make(17, 0.72);

    /// <summary>A panel growing out of its icon.</summary>
    public Spring? Grow => Make(18, 0.80);

    /// <summary>Going away. It never swings, because a bounce on the way out looks like a fault.</summary>
    public Spring? Leave => Make(24, 1);

    /// <summary>An icon under the pointer.</summary>
    public Spring? Lift => Make(26, 0.55);

    /// <summary>An icon being pressed.</summary>
    public Spring? Press => Make(48, 1);

    /// <summary>An icon that has opened something.</summary>
    public Spring? Hop => Make(20, 0.42);

    /// <summary>Contents appearing.</summary>
    public Spring? Fade => Make(16, 1);

    public double Pace => Speed switch { MotionSpeed.Relaxed => 0.7, MotionSpeed.Snappy => 1.4, _ => 1 };

    private Spring? Make(double frequency, double damping) =>
        IsOn ? new(frequency * Pace, Feel == MotionFeel.Calm ? 1 : damping) : null;
}

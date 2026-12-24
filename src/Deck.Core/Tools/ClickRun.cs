using Deck.Core.Edge;

namespace Deck.Core.Tools;

public enum MouseButton { Left, Right, Middle }

/// <summary>What the auto clicker does. A count of 0 means until stopped, and no point means wherever the pointer is.</summary>
public sealed record ClickPlan(MouseButton Button, bool Twice, TimeSpan Every, int Count, PixelPoint? At);

/// <summary>Decides when the next click is due.</summary>
public sealed class ClickRun(ClickPlan plan, TimeSpan firstAt)
{
    private static readonly TimeSpan Retry = TimeSpan.FromMilliseconds(250);

    public ClickPlan Plan { get; } = plan;

    public TimeSpan NextAt { get; private set; } = firstAt;

    /// <summary>How many clicks were really sent.</summary>
    public int Done { get; private set; }

    public bool IsFinished => Plan.Count > 0 && Done >= Plan.Count;

    public bool IsDue(TimeSpan now) => !IsFinished && now >= NextAt;

    /// <summary>Call for each due click, whether it was sent or held back.</summary>
    public void Took(TimeSpan now, bool clicked)
    {
        if (!clicked)
        {
            // One click is owed, so it is tried again soon however long the interval is.
            NextAt = now + (Plan.Every < Retry ? Plan.Every : Retry);
            return;
        }

        // A small delay does not shift the pace, and a long one, such as sleep, is not made up for with a burst.
        NextAt = (now - NextAt < Plan.Every ? NextAt : now) + Plan.Every;
        Done++;
    }
}

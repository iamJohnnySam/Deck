namespace Deck.Core.Tools;

/// <summary>Tells the user's own mouse and keyboard use apart from what Deck sends, which Windows reports as the same thing.</summary>
public sealed class IdleWatch
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(100);
    private TimeSpan? sent;

    /// <summary>When the user last did something.</summary>
    public TimeSpan LastReal { get; private set; }

    /// <summary>Call just before Deck sends input. Windows may report it a moment later.</summary>
    public void Sent(TimeSpan now) => sent = now;

    public void Observe(TimeSpan lastInput)
    {
        if (lastInput > LastReal && !(lastInput >= sent && lastInput <= sent + Delay))
            LastReal = lastInput;
    }
}

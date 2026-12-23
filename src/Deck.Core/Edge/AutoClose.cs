namespace Deck.Core.Edge;

/// <summary>Decides when an open toolbar should close after the pointer leaves it.</summary>
public sealed class AutoClose(TimeSpan delay)
{
    private TimeSpan? outsideSince;
    private bool waitingForPointer;

    public TimeSpan Delay { get; set; } = delay;

    /// <summary>A toolbar opened by keyboard stays until the pointer has been inside it once.</summary>
    public void Opened(bool byKeyboard, TimeSpan now)
    {
        waitingForPointer = byKeyboard;
        outsideSince = null;
    }

    public bool Update(bool pointerInside, bool hold, TimeSpan now)
    {
        if (pointerInside)
            waitingForPointer = false;

        if (pointerInside || hold || waitingForPointer)
        {
            outsideSince = null;
            return false;
        }

        outsideSince ??= now;
        return now - outsideSince >= Delay;
    }
}

using Deck.Core.Edge;

namespace Deck.Modules.AutoClicker;

/// <summary>Tells whether the user is moving the mouse: from the first real movement until it has been still for long enough.</summary>
public sealed class MouseStill(PixelPoint start, TimeSpan stillFor)
{
    /// <summary>A hand resting on the mouse, or the click itself, can shift the pointer this many pixels.</summary>
    private const int Tremble = 2;
    private PixelPoint last = start;
    private TimeSpan? movedAt;

    /// <summary>Call often. The clicker's own point is where its clicks put the pointer, so arriving there is not the user.</summary>
    public bool IsMoving(PixelPoint pointer, PixelPoint? ownPoint, TimeSpan now)
    {
        if (!Near(pointer, last))
        {
            last = pointer;
            if (ownPoint is not { } own || !Near(pointer, own))
                movedAt = now;
        }

        return now - movedAt < stillFor;
    }

    private static bool Near(PixelPoint a, PixelPoint b) => Math.Abs(a.X - b.X) <= Tremble && Math.Abs(a.Y - b.Y) <= Tremble;
}

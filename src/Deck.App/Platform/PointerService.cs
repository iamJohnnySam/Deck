using Deck.Core.Edge;

namespace Deck.App.Platform;

public sealed class PointerService : IPointerService
{
    // Left, right, middle and the two side buttons.
    private static readonly int[] Buttons = [0x01, 0x02, 0x04, 0x05, 0x06];

    private PixelPoint last;

    /// <summary>The last known position is kept while Windows withholds it, for example on the lock screen.</summary>
    public PixelPoint Position => NativeMethods.GetCursorPos(out var p) ? last = new(p.X, p.Y) : last;

    public bool AnyButtonDown => Buttons.Any(b => (NativeMethods.GetAsyncKeyState(b) & 0x8000) != 0);
}

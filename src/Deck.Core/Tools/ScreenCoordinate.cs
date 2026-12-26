namespace Deck.Core.Tools;

public static class ScreenCoordinate
{
    /// <summary>Windows takes positions as 0 to 65535 across all screens, and rounds down when it turns them back into pixels.</summary>
    public static int ToAbsolute(int pixel, int start, int size) => (int)(((long)(pixel - start) * 65536 + size - 1) / size);
}

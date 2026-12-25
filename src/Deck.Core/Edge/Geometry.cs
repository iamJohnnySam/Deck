namespace Deck.Core.Edge;

public enum Side { Left, Right, Top, Bottom }

public static class Sides
{
    /// <summary>True when the bar runs across the screen instead of down it.</summary>
    public static bool IsLevel(this Side side) => side is Side.Top or Side.Bottom;
}

public readonly record struct PixelPoint(int X, int Y);

/// <summary>A rectangle in physical pixels. Right and Bottom are exclusive.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public bool Contains(PixelPoint p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;
}

public sealed record MonitorInfo(string Id, PixelRect Bounds, PixelRect WorkArea, double Scale, bool IsPrimary);

public sealed record EdgeOptions(Side Side, TimeSpan Dwell, double ZoneStart = 0, double ZoneEnd = 1);

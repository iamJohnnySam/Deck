using Deck.Core.Edge;

namespace Deck.Core.Tools;

public enum MovePattern { SideToSide, UpAndDown, Square, Circle, Random }

/// <summary>The points the pointer passes on its way out and back.</summary>
public static class MovePath
{
    public static IReadOnlyList<PixelPoint> Points(MovePattern pattern, int distance, PixelPoint origin, PixelRect screen, int step, Random random)
    {
        // Where there is no room on one side, it goes the other way.
        var right = origin.X + distance < screen.Right ? 1 : -1;
        var down = origin.Y + distance < screen.Bottom ? 1 : -1;
        PixelPoint At(double x, double y) => new(
            Math.Clamp(origin.X + (int)Math.Round(x) * right, screen.X, screen.Right - 1),
            Math.Clamp(origin.Y + (int)Math.Round(y) * down, screen.Y, screen.Bottom - 1));

        var radius = distance / 2.0;
        IEnumerable<PixelPoint> corners = pattern switch
        {
            MovePattern.SideToSide => [At(distance, 0)],
            MovePattern.UpAndDown => [At(0, distance)],
            MovePattern.Square => [At(distance, 0), At(distance, distance), At(0, distance)],
            MovePattern.Circle => Enumerable.Range(1, 23).Select(i => i * Math.Tau / 24)
                .Select(a => At(radius - radius * Math.Cos(a), radius * Math.Sin(a))),
            _ => [At(random.Next(1, distance + 1), random.Next(0, distance + 1))],
        };

        List<PixelPoint> points = [];
        var from = origin;
        foreach (var to in corners.Append(origin))
        {
            var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)) / (double)step));
            for (var i = 1; i <= steps; i++)
                points.Add(new(from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps));
            from = to;
        }

        return points;
    }
}

public static class ScreenCoordinate
{
    /// <summary>Windows takes positions as 0 to 65535 across all screens, and rounds down when it turns them back into pixels.</summary>
    public static int ToAbsolute(int pixel, int start, int size) => (int)(((long)(pixel - start) * 65536 + size - 1) / size);
}

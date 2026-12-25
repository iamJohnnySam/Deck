namespace Deck.Core.Edge;

/// <summary>A rectangle in the units windows are laid out in.</summary>
public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>Finds the place for a panel: beside the bar, level with the icon it belongs to, and on the screen.</summary>
public static class PanelPlacement
{
    /// <param name="start">Where an open panel starts along the bar, to be kept if it only changes size.</param>
    public static Box Place(Side side, Box bar, Box item, double width, double height, Box area, double gap, double? start = null)
    {
        if (side.IsLevel())
        {
            var x = Fit(start ?? item.X + (item.Width - width) / 2, width, area.X + gap, area.Right - gap);
            return new(x, side == Side.Top ? bar.Bottom + gap : bar.Y - gap - height, width, height);
        }

        var y = Fit(start ?? item.Y + (item.Height - height) / 2, height, area.Y + gap, area.Bottom - gap);
        return new(side == Side.Left ? bar.Right + gap : bar.X - gap - width, y, width, height);
    }

    private static double Fit(double start, double length, double from, double to) => Math.Max(from, Math.Min(start, to - length));
}

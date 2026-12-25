using System.Windows;
using System.Windows.Media;
using Deck.Core.Settings;

namespace Deck.App.Themes;

/// <summary>Paints a theme's gradient and pattern. Used by the bar, the settings sidebar and the theme previews.</summary>
public sealed class StripBackdrop : FrameworkElement
{
    public static readonly DependencyProperty ThemeProperty = DependencyProperty.Register(
        nameof(Theme), typeof(ColourTheme), typeof(StripBackdrop), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public ColourTheme? Theme
    {
        get => (ColourTheme?)GetValue(ThemeProperty);
        set => SetValue(ThemeProperty, value);
    }

    public double CornerRadius { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        if (Theme is not { } theme || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        var area = new Rect(RenderSize);
        dc.PushClip(new RectangleGeometry(area, CornerRadius, CornerRadius));
        Draw(dc, theme, area, 1);
        dc.Pop();
    }

    /// <summary>Paints a theme, letting what is already there show through its gradient but not its pattern.</summary>
    internal static void Draw(DrawingContext dc, ColourTheme theme, Rect area, double strength, bool isLevel = false)
    {
        // A level bar is a tall one lying on its side, so that its colours and pattern run along it.
        dc.PushTransform(new MatrixTransform(isLevel ? new(0, 1, 1, 0, area.X, area.Y) : new(1, 0, 0, 1, area.X, area.Y)));
        area = isLevel ? new(0, 0, area.Height, area.Width) : new(area.Size);
        dc.PushOpacity(strength);
        dc.DrawRectangle(Gradient(theme), null, area);
        dc.Pop();
        DrawPattern(dc, theme.Pattern, area);
        dc.Pop();
    }

    private static LinearGradientBrush Gradient(ColourTheme theme)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0.15, 1) };
        for (var i = 0; i < theme.Stops.Count; i++)
        {
            var c = Rgb.Parse(theme.Stops[i]);
            brush.GradientStops.Add(new(Color.FromRgb(c.R, c.G, c.B), i / (double)(theme.Stops.Count - 1)));
        }

        return brush;
    }

    private static void DrawPattern(DrawingContext dc, StripPattern pattern, Rect area)
    {
        var c = Rgb.Parse(ColourTheme.PatternColour(pattern));
        var ink = new SolidColorBrush(Color.FromArgb((byte)(255 * ColourTheme.PatternStrength(pattern)), c.R, c.G, c.B));
        switch (pattern)
        {
            case StripPattern.Web:
                DrawWeb(dc, area, ink);
                break;
            case StripPattern.Dots:
                for (var (y, row) = (7.0, 0); y < area.Height + 4; y += 11, row++)
                    for (var x = row % 2 == 0 ? 6.0 : 12.5; x < area.Width + 4; x += 13)
                        dc.DrawEllipse(ink, null, new(x, y), 2.4, 2.4);
                break;
            case StripPattern.Stripes:
                var stripe = new Pen(ink, 4);
                for (var y = -area.Width; y < area.Height + area.Width; y += 13)
                    dc.DrawLine(stripe, new(-4, y + area.Width + 4), new(area.Width + 4, y - 4));
                break;
            case StripPattern.Waves:
                var wave = new Pen(ink, 3);
                for (var y = 6.0; y < area.Height + 10; y += 13)
                    dc.DrawGeometry(null, wave, Path(new(-14, y), x => new(x, y + 4 * Math.Sin(x * Math.PI / 14)), area.Width + 14));
                break;
            case StripPattern.Weave:
                for (var (y, row) = (0.0, 0); y < area.Height; y += 6, row++)
                    for (var x = row % 2 * 6.0; x < area.Width; x += 12)
                        dc.DrawRoundedRectangle(ink, null, new(x, y + 0.5, 6, 5), 1, 1);
                break;
        }
    }

    /// <summary>Webs hung from alternating sides, their threads sagging between the spokes.</summary>
    private static void DrawWeb(DrawingContext dc, Rect area, Brush thread)
    {
        const int spokes = 16;

        // At this spacing a spoke of each web points straight at the next web, so the threads join up.
        var cell = area.Width * Math.Tan(Math.PI * 2 * 3.5 / spokes);
        var first = Math.Min(cell, area.Height) / 2;
        var thickness = Math.Clamp(area.Width / 17, 3.3, 5);
        for (var (top, flip) = (first - cell / 2, false); top < area.Height; top += cell, flip = !flip)
        {
            var centre = new Point(flip ? 0 : area.Width, top + cell * 0.5);
            var reach = cell * 1.1;
            Point At(double spoke, double distance)
            {
                var angle = Math.PI * 2 * (spoke + 0.5) / spokes;
                return new(centre.X + Math.Cos(angle) * distance, centre.Y + Math.Sin(angle) * distance);
            }

            var tile = new GeometryGroup();
            for (var s = 0; s < spokes; s++)
                tile.Children.Add(new LineGeometry(centre, At(s, reach)));
            for (var (ring, step) = (15.0, 16.0); ring < reach; ring += step, step += 3)
            {
                var figure = new PathFigure { StartPoint = At(0, ring), IsClosed = true };
                for (var s = 0; s < spokes; s++)
                    figure.Segments.Add(new QuadraticBezierSegment(At(s + 0.5, ring * 0.86), At(s + 1, ring), true));
                tile.Children.Add(new PathGeometry([figure]));
            }

            dc.PushClip(new RectangleGeometry(new Rect(area.X, area.Y + top, area.Width, cell)));
            dc.DrawGeometry(null, new Pen(thread, thickness) { LineJoin = PenLineJoin.Round }, tile);
            dc.Pop();
        }
    }

    private static PathGeometry Path(Point start, Func<double, Point> at, double end)
    {
        var line = new PolyLineSegment { IsStroked = true, IsSmoothJoin = true };
        for (var x = start.X; x <= end; x += 2)
            line.Points.Add(at(x));
        return new([new PathFigure(at(start.X), [line], false)]);
    }
}

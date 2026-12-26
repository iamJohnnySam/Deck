using System.Windows;
using System.Windows.Media;

namespace Deck.App.Live;

/// <summary>A line of values from 0 to 1, with the newest at the right.</summary>
public sealed class LoadLine : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(LoadLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(LoadLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Values { get => (IReadOnlyList<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (Values is not { Count: > 1 } values || Stroke is null)
            return;
        var step = ActualWidth / (Deck.Core.Live.Load.Kept - 1);
        var points = values.Select((v, i) => new Point(ActualWidth - (values.Count - 1 - i) * step, 1 + (1 - v) * (ActualHeight - 2))).ToList();
        dc.PushOpacity(0.18);
        dc.DrawGeometry(Stroke, null, Shape([new(points[0].X, ActualHeight), .. points, new(ActualWidth, ActualHeight)], true));
        dc.Pop();
        dc.DrawGeometry(null, new Pen(Stroke, 2) { LineJoin = PenLineJoin.Round }, Shape(points, false));
    }

    private static StreamGeometry Shape(IReadOnlyList<Point> points, bool isFilled)
    {
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(points[0], isFilled, isFilled);
            draw.PolyLineTo([.. points.Skip(1)], true, true);
        }

        shape.Freeze();
        return shape;
    }
}

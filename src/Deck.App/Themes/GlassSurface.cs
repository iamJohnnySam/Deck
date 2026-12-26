using System.Windows;
using System.Windows.Media;
using Deck.Core.Settings;

namespace Deck.App.Themes;

/// <summary>A floating piece of frosted glass: a soft shadow, the blurred desktop, a colour over it and a thin rim.</summary>
public sealed class GlassSurface : FrameworkElement
{
    private const int ShadowReach = 9;
    private static readonly Brush Shadow = Frozen(Color.FromArgb(5, 0, 0, 0));
    private static readonly Pen Rim = FrozenPen(Color.FromArgb(46, 255, 255, 255));
    private static readonly Pen CoverRim = FrozenPen(Color.FromArgb(56, 128, 128, 128));

    public static readonly DependencyProperty ThemeProperty = Register<ColourTheme?>(nameof(Theme), null);
    public static readonly DependencyProperty HasPatternProperty = Register(nameof(HasPattern), true);
    public static readonly DependencyProperty CoverProperty = Register<Brush?>(nameof(Cover), null);
    public static readonly DependencyProperty RadiusProperty = Register(nameof(Radius), 16.0);
    public static readonly DependencyProperty ShapeProperty = Register<Rect?>(nameof(Shape), null);

    /// <summary>The blurred desktop, set once on a window for all its glass. Null leaves plain colour.</summary>
    public static readonly DependencyProperty FrostProperty = Inherited<ImageSource?>("Frost", null);

    /// <summary>Where the whole monitor lies, measured from the window's corner, so the glass lines up with the desktop.</summary>
    public static readonly DependencyProperty ScreenProperty = Inherited("Screen", Rect.Empty);

    /// <summary>Colours the glass like the bar.</summary>
    public ColourTheme? Theme { get => (ColourTheme?)GetValue(ThemeProperty); set => SetValue(ThemeProperty, value); }

    /// <summary>Draws the theme's pattern too. Glass that holds text is easier to read without.</summary>
    public bool HasPattern { get => (bool)GetValue(HasPatternProperty); set => SetValue(HasPatternProperty, value); }

    /// <summary>Colours the glass like a panel, used when there is no theme.</summary>
    public Brush? Cover { get => (Brush?)GetValue(CoverProperty); set => SetValue(CoverProperty, value); }

    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    /// <summary>What to draw while it grows or shrinks. It may reach outside the element.</summary>
    public Rect? Shape { get => (Rect?)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }

    public static void SetFrost(DependencyObject on, ImageSource? value) => on.SetValue(FrostProperty, value);
    public static void SetScreen(DependencyObject on, Rect value) => on.SetValue(ScreenProperty, value);

    /// <summary>The place layout gave an element, without the movement it is in the middle of.</summary>
    public static Point RestingPlace(Visual element, Visual ancestor)
    {
        var place = new Point();
        for (DependencyObject? at = element; at is Visual visual && at != ancestor; at = VisualTreeHelper.GetParent(at))
            place += VisualTreeHelper.GetOffset(visual);
        return place;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var area = Shape ?? new Rect(RenderSize);
        if (area.Width < 1 || area.Height < 1)
            return;
        var radius = Math.Min(Radius, Math.Min(area.Width, area.Height) / 2);
        for (var i = ShadowReach; i > 0; i--)
        {
            var soft = Rect.Inflate(area, i, i);
            soft.Offset(0, 2);
            dc.DrawRoundedRectangle(Shadow, null, soft, radius + i, radius + i);
        }

        dc.PushClip(new RectangleGeometry(area, radius, radius));
        var frost = (ImageSource?)GetValue(FrostProperty);
        var screen = (Rect)GetValue(ScreenProperty);
        var hasFrost = frost is not null && !screen.IsEmpty && Window.GetWindow(this) is not null;
        if (hasFrost)
        {
            var place = RestingPlace(this, Window.GetWindow(this)!);
            dc.DrawImage(frost, new Rect(screen.X - place.X, screen.Y - place.Y, screen.Width, screen.Height));
        }

        if (Theme is { } theme)
        {
            if (!HasPattern)
                theme = theme with { Pattern = default };
            StripBackdrop.Draw(dc, theme, area, hasFrost ? ColourTheme.TintStrength(theme.Pattern) : 1, area.Width > area.Height);
        }
        else
        {
            dc.PushOpacity(hasFrost ? 0.92 : 1);
            dc.DrawRectangle(Cover, null, area);
            dc.Pop();
        }

        dc.Pop();
        dc.DrawRoundedRectangle(null, Theme is null ? CoverRim : Rim, Rect.Inflate(area, -0.5, -0.5), radius - 0.5, radius - 0.5);
    }

    private static Brush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Color colour)
    {
        var pen = new Pen(Frozen(colour), 1);
        pen.Freeze();
        return pen;
    }

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(GlassSurface), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    private static DependencyProperty Inherited<T>(string name, T value) => DependencyProperty.RegisterAttached(
        name, typeof(T), typeof(GlassSurface),
        new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));
}

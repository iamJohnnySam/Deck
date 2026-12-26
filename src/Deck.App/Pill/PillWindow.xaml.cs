using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Deck.App.Platform;
using Deck.App.Themes;
using Deck.Core.Edge;
using Deck.Core.Pill;
using Deck.Core.Settings;

namespace Deck.App.Pill;

/// <summary>The pill on the screen. The window is larger than the glass drawn in it, and the rest of it lets the mouse through.</summary>
public sealed partial class PillWindow : Window, IPillSurface
{
    private const double WindowWidth = 420;
    private const double WindowHeight = 500;
    private const double Gap = 8;
    private static readonly Size TuckedSize = new(72, 5);

    private readonly LiveSettings<AppearanceSettings> appearance;
    private readonly Wallpaper? wallpaper;
    private readonly nint handle;
    private readonly ObservableCollection<PillItem> items = [];
    private readonly ObservableCollection<PillItem> others = [];
    private readonly MovingNumber width, height, away, smallSeen, openSeen;
    private readonly RectangleGeometry clip = new() { RadiusX = 20, RadiusY = 20 };
    private MonitorInfo? monitor;
    private PillShape shape;
    private bool isAtBottom;

    public PillWindow(LiveSettings<AppearanceSettings> appearance, Wallpaper? wallpaper = null)
    {
        (this.appearance, this.wallpaper) = (appearance, wallpaper);
        InitializeComponent();
        Rows.ItemsSource = items;
        Others.ItemsSource = others;
        width = new(TuckedSize.Width, _ => Draw());
        height = new(TuckedSize.Height, _ => Draw());
        away = new(1, _ => Draw());
        smallSeen = new(0, seen => See(SmallBody, seen));
        openSeen = new(0, seen => See(OpenBody, seen));
        See(SmallBody, 0);
        See(OpenBody, 0);
        Body.Clip = clip;
        SmallBody.SizeChanged += (_, _) => Fit();
        OpenBody.SizeChanged += (_, _) => Fit();
        appearance.Changed += Place;
        if (wallpaper is not null)
            wallpaper.Changed += Place;

        handle = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle,
            NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle) | NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate);
    }

    public event Action<string, string>? Pressed;

    /// <summary>What the pill is on its way to, in the window's own units.</summary>
    public Rect Outline => shape == PillShape.Away ? Rect.Empty : Lie(width.Target, height.Target, 0);

    public bool Contains(PixelPoint p)
    {
        if (monitor is null || shape == PillShape.Away || !NativeMethods.GetWindowRect(handle, out var r))
            return false;
        var at = new Point((p.X - r.Left) / monitor.Scale, (p.Y - r.Top) / monitor.Scale);
        var reach = Outline;

        // The edge itself counts, so the pointer can be pushed against it.
        reach.Union(new Point(reach.X, isAtBottom ? WindowHeight : 0));
        reach.Inflate(4, 4);
        return reach.Contains(at);
    }

    public void Show(PillView view, MonitorInfo monitor, bool isAtBottom)
    {
        var isMoved = monitor != this.monitor || isAtBottom != this.isAtBottom;
        var wasAway = shape == PillShape.Away;
        (this.monitor, this.isAtBottom, shape) = (monitor, isAtBottom, view.Shape);
        if (view.Shape == PillShape.Away)
        {
            Leave();
            return;
        }

        Fill(view);
        if (wasAway || isMoved)
        {
            var edge = isAtBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            SmallBody.VerticalAlignment = OpenBody.VerticalAlignment = edge;
            SmallBody.Margin = OpenBody.Margin = isAtBottom ? new(0, 0, 0, Gap) : new(0, Gap, 0, 0);
            Place();
            Show();
            Place();
        }

        UpdateLayout();
        if (wasAway && away.Shown >= 1)
        {
            // It comes in at its own size, and only grows from one it already had.
            var size = Wanted();
            width.Put(size.Width);
            height.Put(size.Height);
        }

        away.Go(0, Mover.Choice.Arrive);
        smallSeen.Go(shape == PillShape.Small ? 1 : 0, Mover.Choice.Fade);
        openSeen.Go(shape == PillShape.Open ? 1 : 0, Mover.Choice.Fade);
        Fit();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel = Application.Current is { ShutdownMode: ShutdownMode.OnExplicitShutdown } && !Dispatcher.HasShutdownStarted;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Place();
    }

    private void Leave() => away.Go(1, Mover.Choice.Leave, () =>
    {
        if (shape != PillShape.Away)
            return;
        Hide();
        smallSeen.Put(0);
        openSeen.Put(0);
        items.Clear();
    });

    /// <summary>Changes what is there card by card, so nothing that stays is drawn anew.</summary>
    private void Fill(PillView view)
    {
        for (var i = 0; i < view.Cards.Count; i++)
        {
            var card = view.Cards[i];
            var known = items.FirstOrDefault(item => item.Card.Id == card.Id);
            if (known is null)
            {
                items.Insert(i, new(card));
                continue;
            }

            known.Card = card;
            var from = items.IndexOf(known);
            if (from != i)
                items.Move(from, i);
        }

        while (items.Count > view.Cards.Count)
            items.RemoveAt(items.Count - 1);

        // What a tucked or closing pill last said fades with it.
        if (view.Shape != PillShape.Small)
            return;
        FrontBody.DataContext = items[0];
        SmallLevel.Visibility = items[0] is { HasLevel: true, Card.Urgency: PillUrgency.Brief } ? Visibility.Visible : Visibility.Collapsed;
        if (!others.SequenceEqual(items.Skip(1)))
        {
            others.Clear();
            foreach (var other in items.Skip(1))
                others.Add(other);
        }
    }

    private Size Wanted() => shape switch
    {
        PillShape.Tucked => TuckedSize,
        PillShape.Open => new(OpenBody.ActualWidth, OpenBody.ActualHeight),
        _ => new(SmallBody.ActualWidth, SmallBody.ActualHeight),
    };

    private void Fit()
    {
        if (shape == PillShape.Away || Wanted() is not { Width: > 0, Height: > 0 } size)
            return;
        width.Go(size.Width, Mover.Choice.Grow);
        height.Go(size.Height, Mover.Choice.Grow);
        Draw();
    }

    private Rect Lie(double width, double height, double away)
    {
        // A tucked pill lies against the edge.
        var gap = Math.Min(Gap, height / 2) - away * (height + Gap * 2);
        return new((WindowWidth - width) / 2, isAtBottom ? WindowHeight - gap - height : gap, width, height);
    }

    private void Draw()
    {
        if (openSeen is null)
            return;
        var outline = Lie(Math.Max(1, width.Shown), Math.Max(1, height.Shown), away.Shown);
        Glass.Shape = outline;
        clip.RadiusX = clip.RadiusY = Math.Min(20, Math.Min(outline.Width, outline.Height) / 2);
        clip.Rect = outline;
    }

    /// <summary>What cannot be seen cannot be pressed, and screen readers pass it by.</summary>
    private static void See(UIElement what, double seen)
    {
        what.Opacity = Math.Clamp(seen, 0, 1);
        what.Visibility = seen > 0.01 ? Visibility.Visible : Visibility.Hidden;
    }

    private void Place()
    {
        if (monitor is null || shape == PillShape.Away)
            return;
        Root.Opacity = appearance.Current.Opacity;
        var (area, scale) = (monitor.WorkArea, monitor.Scale);
        var (w, h) = ((int)(WindowWidth * scale), (int)(WindowHeight * scale));
        var (x, y) = (area.X + (area.Width - w) / 2, isAtBottom ? area.Bottom - h : area.Y);
        GlassSurface.SetFrost(Root, appearance.Current.Glass && !SystemParameters.HighContrast ? wallpaper?.On(monitor)?.Frost : null);
        GlassSurface.SetScreen(Root, new((monitor.Bounds.X - x) / scale, (monitor.Bounds.Y - y) / scale, monitor.Bounds.Width / scale, monitor.Bounds.Height / scale));
        NativeMethods.SetWindowPos(handle, NativeMethods.HwndTopmost, x, y, w, h, NativeMethods.SwpNoActivate);
    }

    private void OnPressed(object sender, RoutedEventArgs e)
    {
        var button = (FrameworkElement)sender;
        if (button is { Tag: string card, DataContext: PillButton pressed })
            Pressed?.Invoke(card, pressed.Id);
    }
}

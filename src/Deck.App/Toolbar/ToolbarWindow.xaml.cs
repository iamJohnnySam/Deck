using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Deck.App.Apps;
using Deck.App.Platform;
using Deck.App.Themes;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Motion;
using Deck.Core.Settings;
using Microsoft.Win32;

namespace Deck.App.Toolbar;

/// <summary>The toolbar on screen. It is placed in physical pixels, so mixed display scaling cannot shift it.</summary>
public sealed partial class ToolbarWindow : Window, IToolbarSurface
{
    private const double PanelWidth = 340;
    private const double PanelGap = 10;

    /// <summary>Room beyond a panel for its shadow and for swinging past its place.</summary>
    private const double Spare = 26;

    /// <summary>Between an island and the screen edge.</summary>
    private const double EdgeGap = 8;

    /// <summary>Between an island's rim and its icons.</summary>
    private const double Inset = 5;
    private const double WebPanelHeight = 600;
    private const string PinFormat = "Deck.Pin";

    public static readonly DependencyProperty FlowProperty = DependencyProperty.Register(
        nameof(Flow), typeof(Orientation), typeof(ToolbarWindow), new PropertyMetadata(Orientation.Vertical));

    private readonly ToolbarViewModel viewModel;
    private readonly LiveSettings<AppearanceSettings> appearance;
    private readonly Wallpaper? wallpaper;
    private readonly nint handle;
    private readonly MenuHold menuHold;
    private readonly (ContentControl View, MovingNumber Offset)[] islands;
    private readonly MovingNumber panelX, panelY, panelWidth, panelHeight, panelFade;
    private readonly RectangleGeometry panelClip = new();
    private MonitorInfo? monitor;
    private Side side;
    private Point pressedAt;
    private Box panelPlace;
    private TimeSpan? lastClick;
    private bool isPanelShown;
    private bool isPanelQueued;
    private bool isHiding;

    public ToolbarWindow(ToolbarViewModel viewModel, LiveSettings<AppearanceSettings> appearance, Wallpaper? wallpaper = null)
    {
        (this.viewModel, this.appearance, this.wallpaper) = (viewModel, appearance, wallpaper);
        menuHold = new(open => MenuOpenChanged?.Invoke(open));
        InitializeComponent();
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelChanged;
        appearance.Changed += Place;
        if (wallpaper is not null)
            wallpaper.Changed += Place;

        islands = [.. new[] { OwnIsland, LiveIsland, AppsIsland, PinsIsland }.Select(view =>
        {
            var place = new TranslateTransform();
            view.RenderTransform = place;
            return (view, new MovingNumber(0, away => (place.X, place.Y) = Flow == Orientation.Vertical ? (away, 0.0) : (0.0, away)));
        })];
        panelX = new(0, _ => ShapePanel());
        panelY = new(0, _ => ShapePanel());
        panelWidth = new(0, _ => ShapePanel());
        panelHeight = new(0, _ => ShapePanel());
        panelFade = new(0, seen => PanelBody.Opacity = Math.Clamp(seen, 0, 1));
        PanelBody.Clip = panelClip;
        PanelBox.SizeChanged += (_, _) => FitPanel();

        handle = new WindowInteropHelper(this).EnsureHandle();
        SetStyle(NativeMethods.WsExToolWindow, true);
        SetStyle(NativeMethods.WsExNoActivate, true);
        HwndSource.FromHwnd(handle).AddHook(OnMessage);
        PreviewMouseDown += (_, _) => TakeFocus();
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => lastClick = Mover.Now), handledEventsToo: true);
    }

    /// <summary>The direction the islands and their icons follow each other in.</summary>
    public Orientation Flow
    {
        get => (Orientation)GetValue(FlowProperty);
        private set => SetValue(FlowProperty, value);
    }

    /// <summary>Set while a menu or file window belonging to the toolbar is open.</summary>
    public event Action<bool>? MenuOpenChanged;
    public event Action? EscapePressed;

    /// <summary>
    /// Whether what is typed comes here. IsActive alone can stay true when the bar never came to the front, as when it opens while the PC is locked.
    /// </summary>
    private bool HasKeyboard => IsActive && NativeMethods.GetForegroundWindow() == handle;

    public bool HasActiveInput => HasKeyboard && Keyboard.FocusedElement is TextBoxBase;

    /// <summary>
    /// Whether a point belongs to the open toolbar: the whole length of its edge, up to the monitor's own edge, and the open panel.
    /// </summary>
    public bool Contains(PixelPoint p)
    {
        if (monitor is null || !monitor.Bounds.Contains(p) || !NativeMethods.GetWindowRect(handle, out var r))
            return false;
        var bar = StripWidth * monitor.Scale;
        var isOnBar = side switch
        {
            Side.Left => p.X < r.Left + bar,
            Side.Right => p.X >= r.Right - bar,
            Side.Top => p.Y < r.Top + bar,
            _ => p.Y >= r.Bottom - bar,
        };
        if (isOnBar || !isPanelShown)
            return isOnBar;

        const double near = PanelGap + 4;
        var (x, y) = ((p.X - r.Left) / monitor.Scale, (p.Y - r.Top) / monitor.Scale);
        return x >= panelPlace.X - near && x < panelPlace.Right + near && y >= panelPlace.Y - near && y < panelPlace.Bottom + near;
    }

    public void Show(MonitorInfo monitor, Side side, bool takeFocus)
    {
        var isPartlyThere = IsVisible && monitor.Id == this.monitor?.Id && side == this.side;
        (this.monitor, isHiding, Root.IsHitTestVisible) = (monitor, false, true);
        wallpaper?.Refresh();
        TurnTo(side);

        // Out of sight before the window shows, or its first picture would be of the finished toolbar.
        if (!isPartlyThere)
        {
            PutPanelAway();
            foreach (var (_, offset) in islands)
                offset.Put(Mover.Choice.IsOn ? Away : 0);
        }

        Place();
        Show();
        Place();
        UpdateLayout();
        foreach (var (view, offset) in islands)
            offset.Go(0, Mover.Choice.Arrive, delay: isPartlyThere ? default : Lag(view));
        QueuePanel();
        _ = viewModel.CheckPinsAsync();
        if (takeFocus)
        {
            TakeFocus();
            Bar.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
    }

    public void Refit(MonitorInfo monitor)
    {
        this.monitor = monitor;
        Place();
    }

    void IToolbarSurface.Hide()
    {
        SetStyle(NativeMethods.WsExNoActivate, true);
        (isHiding, Root.IsHitTestVisible) = (true, false);

        // An icon that has just opened something is seen to hop first, and a panel goes back into the bar before that leaves.
        var wait = TimeSpan.FromMilliseconds(!Mover.Choice.IsOn ? 0 : Mover.Now - lastClick < TimeSpan.FromMilliseconds(150) ? 220 : isPanelShown ? 70 : 0);
        ShrinkPanel();
        var left = islands.Length;
        foreach (var (_, offset) in islands)
        {
            offset.Go(Away, Mover.Choice.Leave, () =>
            {
                // It may have been opened again on the way.
                if (--left > 0 || !isHiding)
                    return;
                isHiding = false;
                Hide();
                PutPanelAway();
                viewModel.ClosePanel();
            }, wait);
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Place();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            EscapePressed?.Invoke();
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 on the toolbar hides it; Exit in the tray menu ends Deck.
        if (Application.Current is { ShutdownMode: ShutdownMode.OnExplicitShutdown } && !Dispatcher.HasShutdownStarted)
        {
            e.Cancel = true;
            EscapePressed?.Invoke();
        }

        base.OnClosing(e);
    }

    private double StripWidth => appearance.Current.IconSize + 16 + Inset * 2 + EdgeGap;

    /// <summary>How far an island moves to be out of sight.</summary>
    private double Away => side is Side.Left or Side.Top ? -StripWidth - Spare : StripWidth + Spare;

    /// <summary>Islands far from the pointer set out later, so the bar comes out from under it.</summary>
    private TimeSpan Lag(FrameworkElement island)
    {
        if (monitor is null || !NativeMethods.GetCursorPos(out var pointer) || !NativeMethods.GetWindowRect(handle, out var r))
            return default;
        var place = GlassSurface.RestingPlace(island, this);
        var distance = side.IsLevel()
            ? (pointer.X - r.Left) / monitor.Scale - place.X - island.ActualWidth / 2
            : (pointer.Y - r.Top) / monitor.Scale - place.Y - island.ActualHeight / 2;
        return TimeSpan.FromMilliseconds(Math.Min(120, Math.Abs(distance) * 0.25) / Mover.Choice.Pace);
    }

    private void TurnTo(Side side)
    {
        this.side = IconMotion.Side = side;
        Flow = side.IsLevel() ? Orientation.Horizontal : Orientation.Vertical;
        (Bar.HorizontalAlignment, Bar.VerticalAlignment) = side switch
        {
            Side.Left => (HorizontalAlignment.Left, VerticalAlignment.Center),
            Side.Right => (HorizontalAlignment.Right, VerticalAlignment.Center),
            Side.Top => (HorizontalAlignment.Center, VerticalAlignment.Top),
            _ => (HorizontalAlignment.Center, VerticalAlignment.Bottom),
        };
        foreach (var (view, _) in islands)
            DockPanel.SetDock(view, side.IsLevel() ? Dock.Left : Dock.Top);
        Resources["GlassInset"] = Edges(EdgeGap, 0, 0);
        Resources["EdgePad"] = Edges(EdgeGap + Inset, 1, Inset);
        Resources["IslandPad"] = Edges(0, Inset - 1, 0);
        Resources["IslandGap"] = Edges(0, 4, 0);

        // Space at the screen edge, at both ends along the bar, and on the side facing the screen.
        Thickness Edges(double edge, double ends, double inner) => side switch
        {
            Side.Left => new(edge, ends, inner, ends),
            Side.Right => new(inner, ends, edge, ends),
            Side.Top => new(ends, edge, ends, inner),
            _ => new(ends, inner, ends, edge),
        };
    }

    private void Place()
    {
        if (monitor is null)
            return;
        Root.Opacity = appearance.Current.Opacity;
        var (area, scale) = (monitor.WorkArea, monitor.Scale);
        var (width, height) = (area.Width / scale, area.Height / scale);
        PanelBox.MaxHeight = Math.Max(120, side.IsLevel() ? Math.Min(620, height - StripWidth - PanelGap * 2) : Math.Min(760, height - PanelGap * 2));
        AppsIsland.MaxHeight = side.IsLevel() ? double.PositiveInfinity : height * 0.5;
        AppsIsland.MaxWidth = side.IsLevel() ? width * 0.5 : double.PositiveInfinity;

        var depth = StripWidth + PanelGap + Spare + (side.IsLevel() ? PanelBox.MaxHeight : PanelWidth);
        var pixels = Math.Min((int)Math.Ceiling(depth * scale), side.IsLevel() ? area.Height : area.Width);
        var (x, y, w, h) = side switch
        {
            Side.Left => (area.X, area.Y, pixels, area.Height),
            Side.Right => (area.Right - pixels, area.Y, pixels, area.Height),
            Side.Top => (area.X, area.Y, area.Width, pixels),
            _ => (area.X, area.Bottom - pixels, area.Width, pixels),
        };
        GlassSurface.SetFrost(Root, appearance.Current.Glass && !SystemParameters.HighContrast ? wallpaper?.On(monitor)?.Frost : null);
        GlassSurface.SetScreen(Root, new((monitor.Bounds.X - x) / scale, (monitor.Bounds.Y - y) / scale, monitor.Bounds.Width / scale, monitor.Bounds.Height / scale));
        NativeMethods.SetWindowPos(handle, NativeMethods.HwndTopmost, x, y, w, h, NativeMethods.SwpNoActivate);
    }

    /// <summary>The icon the panel belongs to, or the middle of the bar.</summary>
    private Box PanelOrigin()
    {
        var item = viewModel.Live.Concat(viewModel.Apps).FirstOrDefault(i => i.IsSelected);
        if (item is not null && (LiveItems.ItemContainerGenerator.ContainerFromItem(item) ?? AppItems.ItemContainerGenerator.ContainerFromItem(item)) is FrameworkElement { ActualWidth: > 0 } icon)
            return Resting(icon, (Thickness)Resources["EdgePad"]);
        return Resting(Bar, new(0)) is var bar && side.IsLevel()
            ? new(bar.X + bar.Width / 2 - 20, bar.Y, 40, bar.Height)
            : new(bar.X, bar.Y + bar.Height / 2 - 20, bar.Width, 40);

        Box Resting(FrameworkElement view, Thickness pad)
        {
            var at = GlassSurface.RestingPlace(view, Root);
            return new(at.X + pad.Left, at.Y + pad.Top, Math.Max(1, view.ActualWidth - pad.Left - pad.Right), Math.Max(1, view.ActualHeight - pad.Top - pad.Bottom));
        }
    }

    private Box FindPanelPlace(double? start)
    {
        var (width, height) = (Root.ActualWidth, Root.ActualHeight);
        var bar = side switch
        {
            Side.Left => new Box(0, 0, StripWidth, height),
            Side.Right => new(width - StripWidth, 0, StripWidth, height),
            Side.Top => new(0, 0, width, StripWidth),
            _ => new(0, height - StripWidth, width, StripWidth),
        };
        return PanelPlacement.Place(side, bar, PanelOrigin(), PanelBox.ActualWidth, PanelBox.ActualHeight, new(0, 0, width, height), PanelGap, start);
    }

    /// <summary>Shows what the view model now says. Going from one app to the next closes and opens it at once, which must not show.</summary>
    private void ShowPanel()
    {
        isPanelQueued = false;
        if (isHiding)
            return;
        if (!viewModel.IsPanelOpen)
        {
            ShrinkPanel();
            return;
        }

        var isNew = !ReferenceEquals(PanelContent.Content, viewModel.Panel) || PanelTitle.Text != (viewModel.PanelTitle ?? "");
        (PanelTitle.Text, PanelMessage.Text, PanelContent.Content) = (viewModel.PanelTitle ?? "", viewModel.Message ?? "", viewModel.Panel);
        PanelContent.Height = viewModel.Panel is PanelView ? WebPanelHeight : double.NaN;
        PinArea.Visibility = viewModel.IsAddingPin ? Visibility.Visible : Visibility.Collapsed;
        if (isPanelShown && !isNew)
            return;

        var wasAway = PanelBox.Visibility != Visibility.Visible;
        (PanelBox.Visibility, isPanelShown) = (Visibility.Visible, true);
        UpdateLayout();
        if (wasAway)
            PutPanel(PanelOrigin());
        if (isNew || wasAway)
            panelFade.Put(0);
        panelFade.Go(1, Mover.Choice.Fade, delay: TimeSpan.FromMilliseconds(60));
        MovePanel(FindPanelPlace(null));
    }

    /// <summary>The open panel's contents have become taller or shorter.</summary>
    private void FitPanel()
    {
        if (isPanelShown && !isPanelQueued && PanelBox.Visibility == Visibility.Visible)
            MovePanel(FindPanelPlace(side.IsLevel() ? panelPlace.X : panelPlace.Y));
    }

    private void MovePanel(Box place)
    {
        panelPlace = place;
        Canvas.SetLeft(PanelBox, place.X);
        Canvas.SetTop(PanelBox, place.Y);
        SendPanel(place, Mover.Choice.Grow, null);
        ShapePanel();
    }

    private void ShrinkPanel()
    {
        if (!isPanelShown)
            return;
        isPanelShown = false;
        panelFade.Go(0, Mover.Choice.Press);
        SendPanel(PanelOrigin(), Mover.Choice.Leave, () =>
        {
            if (!isPanelShown)
                PutPanelAway();
        });
    }

    private void PutPanelAway()
    {
        isPanelShown = false;
        PanelBox.Visibility = Visibility.Collapsed;
        PanelContent.Content = null;
    }

    private void PutPanel(Box place)
    {
        panelX.Put(place.X);
        panelY.Put(place.Y);
        panelWidth.Put(place.Width);
        panelHeight.Put(place.Height);
    }

    private void SendPanel(Box to, Spring? spring, Action? then)
    {
        var left = 4;
        void Arrived()
        {
            if (--left == 0)
                then?.Invoke();
        }

        panelX.Go(to.X, spring, Arrived);
        panelY.Go(to.Y, spring, Arrived);
        panelWidth.Go(to.Width, spring, Arrived);
        panelHeight.Go(to.Height, spring, Arrived);
    }

    /// <summary>Draws the panel's outline where its springs are. The contents keep their size and place, and show as the outline uncovers them.</summary>
    private void ShapePanel()
    {
        if (panelHeight is null)
            return;
        var shape = new Rect(panelX.Shown - panelPlace.X, panelY.Shown - panelPlace.Y, Math.Max(0, panelWidth.Shown), Math.Max(0, panelHeight.Shown));
        PanelGlass.Shape = shape;
        panelClip.RadiusX = panelClip.RadiusY = Math.Min(PanelGlass.Radius, Math.Min(shape.Width, shape.Height) / 2);
        panelClip.Rect = shape;
    }

    private void QueuePanel()
    {
        if (isPanelQueued)
            return;
        isPanelQueued = true;
        Dispatcher.BeginInvoke(ShowPanel, System.Windows.Threading.DispatcherPriority.Send);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ToolbarViewModel.Panel) or nameof(ToolbarViewModel.PanelTitle) or nameof(ToolbarViewModel.Message) or nameof(ToolbarViewModel.IsAddingPin))
            QueuePanel();

        if (e.PropertyName == nameof(ToolbarViewModel.IsAddingPin) && viewModel.IsAddingPin)
            Dispatcher.BeginInvoke(NewPinBox.Focus, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>
    /// The bar does not take the keyboard while it only shows, so typing elsewhere goes on. A click on it must, or a text box in a panel
    /// shows a caret while what is typed goes to the program behind. Windows asks before a click activates a window, and that is the one
    /// moment it lets the bar come forward, so the bar says yes there.
    /// </summary>
    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != NativeMethods.WmMouseActivate || HasKeyboard)
            return 0;
        SetStyle(NativeMethods.WsExNoActivate, false);
        handled = true;
        return NativeMethods.MaActivate;
    }

    private void TakeFocus()
    {
        if (HasKeyboard)
            return;
        SetStyle(NativeMethods.WsExNoActivate, false);
        Activate();
        if (NativeMethods.SetForegroundWindow(handle))
            return;

        // Windows can still refuse, as it does a window that wants the keyboard from a program that was not clicked. Sharing the
        // keyboard with the program in front for a moment is the usual way to be let through.
        var front = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out _);
        var own = NativeMethods.GetCurrentThreadId();
        if (front == 0 || front == own || !NativeMethods.AttachThreadInput(own, front, true))
            return;
        NativeMethods.SetForegroundWindow(handle);
        Activate();
        NativeMethods.AttachThreadInput(own, front, false);
    }

    private void SetStyle(int flag, bool on)
    {
        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle, on ? style | (nint)flag : style & ~(nint)flag);
    }

    /// <summary>The app or pin a button stands for, or null when the bar has just been drawn again without that button.</summary>
    public static StripItem? ItemOf(object sender) => ((FrameworkElement)sender).DataContext as StripItem;

    private void OnItemClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item)
            return;
        if (item.Pin is null)
            viewModel.ActivateApp(item.Id);
        else
            viewModel.ActivatePin(item.Id);
    }

    private void OnItemMenu(object sender, ContextMenuEventArgs e)
    {
        var button = (Button)sender;
        if (ItemOf(sender) is not { } item)
        {
            e.Handled = true;
            return;
        }

        var menu = button.ContextMenu!;
        menu.Items.Clear();
        foreach (var entry in item.Menu)
        {
            if (entry.SeparatorBefore)
                menu.Items.Add(new Separator());
            var choice = new MenuItem { Header = entry.Label };
            choice.Click += (_, _) => viewModel.RunMenu(item, entry);
            menu.Items.Add(choice);
        }

        BarMenu.PlaceBeside(button, side);
        menuHold.Opened(menu);
        menu.Closed -= OnMenuClosed;
        menu.Closed += OnMenuClosed;
    }

    private void OnStripMenuOpened(object sender, RoutedEventArgs e) => menuHold.Opened(sender);
    private void OnPinItem(object sender, RoutedEventArgs e) => viewModel.ShowAddPinCommand.Execute(null);
    private void OnSettings(object sender, RoutedEventArgs e) => viewModel.OpenSettingsCommand.Execute(null);

    private void OnMenuClosed(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        menuHold.Closed(menu, reopened: menu.IsOpen);
    }

    private void OnChooseFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose an item to pin", DereferenceLinks = false };
        if (ShowDialogOverToolbar(dialog))
            PinChosen(dialog.FileName);
    }

    private void OnChooseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to pin" };
        if (ShowDialogOverToolbar(dialog))
            PinChosen(dialog.FolderName);
    }

    private void PinChosen(string path)
    {
        // Editing the path keeps the toolbar open while the reason is read.
        if (!viewModel.PinChosen(path))
            NewPinBox.Focus();
    }

    private bool ShowDialogOverToolbar(CommonDialog dialog)
    {
        MenuOpenChanged?.Invoke(true);
        try
        {
            return dialog.ShowDialog(this) == true;
        }
        finally
        {
            MenuOpenChanged?.Invoke(false);
        }
    }

    private void OnItemPressed(object sender, MouseButtonEventArgs e) => pressedAt = e.GetPosition(this);

    private void OnItemDragged(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || ItemOf(sender) is not { Pin: not null } item)
            return;
        var moved = e.GetPosition(this) - pressedAt;
        if (Math.Abs(side.IsLevel() ? moved.X : moved.Y) > SystemParameters.MinimumVerticalDragDistance * 2)
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(PinFormat, item.Id), DragDropEffects.Move);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(PinFormat) ? DragDropEffects.Move
            : e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText) ? DragDropEffects.Link | (e.AllowedEffects & DragDropEffects.Copy)
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(PinFormat) is string id)
            viewModel.MovePin(id, PinIndexAt(e.GetPosition(PinItems)));
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            foreach (var file in files)
                viewModel.AddPin(file);
        else if (e.Data.GetData(DataFormats.UnicodeText) is string text)
            viewModel.AddPin(text);
    }

    private int PinIndexAt(Point at)
    {
        if (viewModel.Pins.Count == 0)
            return 0;
        var (along, length) = side.IsLevel() ? (at.X, PinItems.ActualWidth) : (at.Y, PinItems.ActualHeight);
        return (int)Math.Floor(Math.Max(0, along) / (length / viewModel.Pins.Count));
    }

    /// <summary>A mouse wheel only turns up and down, and a bar at the top or bottom scrolls sideways.</summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (!side.IsLevel())
            return;
        var scroller = (ScrollViewer)sender;
        scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta);
        e.Handled = true;
    }
}

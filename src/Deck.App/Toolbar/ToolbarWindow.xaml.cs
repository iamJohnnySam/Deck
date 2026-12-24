using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Settings;
using Microsoft.Win32;

namespace Deck.App.Toolbar;

/// <summary>The toolbar on screen. It is placed in physical pixels, so mixed display scaling cannot shift it.</summary>
public sealed partial class ToolbarWindow : Window, IToolbarSurface
{
    private const double PanelWidth = 340;
    private static readonly TimeSpan SlideTime = TimeSpan.FromMilliseconds(150);
    private const string PinFormat = "Deck.Pin";

    private readonly ToolbarViewModel viewModel;
    private readonly LiveSettings<AppearanceSettings> appearance;
    private readonly nint handle;
    private readonly MenuHold menuHold;
    private MonitorInfo? monitor;
    private Side side;
    private Point pressedAt;
    private bool isPanelShown;
    private bool isPanelQueued;
    private bool isHiding;

    public ToolbarWindow(ToolbarViewModel viewModel, LiveSettings<AppearanceSettings> appearance)
    {
        (this.viewModel, this.appearance) = (viewModel, appearance);
        menuHold = new(open => MenuOpenChanged?.Invoke(open));
        InitializeComponent();
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelChanged;
        appearance.Changed += Place;

        handle = new WindowInteropHelper(this).EnsureHandle();
        SetStyle(NativeMethods.WsExToolWindow, true);
        SetStyle(NativeMethods.WsExNoActivate, true);
        PreviewMouseDown += (_, _) => TakeFocus();
    }

    /// <summary>Set while a menu or file window belonging to the toolbar is open.</summary>
    public event Action<bool>? MenuOpenChanged;
    public event Action? EscapePressed;

    public bool HasActiveInput => IsActive && Keyboard.FocusedElement is TextBoxBase;

    /// <summary>The toolbar's area, extended to the monitor's edge so a side taskbar leaves no gap.</summary>
    public PixelRect Bounds
    {
        get
        {
            // The window keeps room for the panel. While that is closed, the room is see-through and clicks go past it.
            if (monitor is null || !NativeMethods.GetWindowRect(handle, out var r))
                return default;
            var width = Math.Min((int)Math.Ceiling((StripWidth + (viewModel.IsPanelOpen ? PanelWidth : 0)) * monitor.Scale), r.Right - r.Left);
            return side == Side.Left
                ? new(monitor.Bounds.X, r.Top, r.Left + width - monitor.Bounds.X, r.Bottom - r.Top)
                : new(r.Right - width, r.Top, monitor.Bounds.Right - (r.Right - width), r.Bottom - r.Top);
        }
    }

    public void Show(MonitorInfo monitor, Side side, bool takeFocus)
    {
        var isPartlyThere = IsVisible && monitor.Id == this.monitor?.Id && side == this.side;
        (this.monitor, this.side, isHiding, Slider.IsHitTestVisible) = (monitor, side, false, true);
        DockPanel.SetDock(Strip, side == Side.Left ? Dock.Left : Dock.Right);
        // Out of sight before the window shows, or its first picture would be of the finished toolbar.
        if (!isPartlyThere)
            Put(Slide, IsAnimated ? Away(StripWidth) : 0);
        Place();
        Show();
        Place();
        Move(Slide, 0, null);
        _ = viewModel.CheckPinsAsync();
        if (takeFocus)
        {
            TakeFocus();
            Strip.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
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
        (isHiding, Slider.IsHitTestVisible) = (true, false);
        Move(Slide, Away(StripWidth + (isPanelShown ? PanelWidth : 0)), () =>
        {
            // It may have been opened again on the way.
            if (!isHiding)
                return;
            isHiding = false;
            Hide();
            viewModel.ClosePanel();
        });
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

    private void Place()
    {
        if (monitor is null)
            return;
        Slider.Opacity = appearance.Current.Opacity;
        var area = monitor.WorkArea;
        var pixels = Math.Min((int)Math.Ceiling((StripWidth + PanelWidth) * monitor.Scale), area.Width);
        NativeMethods.SetWindowPos(handle, NativeMethods.HwndTopmost,
            side == Side.Left ? area.X : area.Right - pixels, area.Y, pixels, area.Height, NativeMethods.SwpNoActivate);
    }

    private double StripWidth => appearance.Current.IconSize + 32;
    private bool IsAnimated => appearance.Current.Animate && SystemParameters.ClientAreaAnimation;

    /// <summary>This far towards the screen edge.</summary>
    private double Away(double distance) => side == Side.Left ? -distance : distance;

    private static void Put(TranslateTransform slide, double x)
    {
        slide.BeginAnimation(TranslateTransform.XProperty, null);
        slide.X = x;
    }

    /// <summary>Slides from wherever it is now, so that turning back half-way does not jump.</summary>
    private void Move(TranslateTransform slide, double to, Action? then)
    {
        var from = slide.X;
        Put(slide, to);
        if (!IsAnimated || !IsVisible || from == to)
        {
            then?.Invoke();
            return;
        }

        var move = new DoubleAnimation(from, to, SlideTime) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        if (then is not null)
            move.Completed += (_, _) => then();
        slide.BeginAnimation(TranslateTransform.XProperty, move);
    }

    /// <summary>Shows what the view model now says. Going from one app to the next closes and opens it at once, which must not show.</summary>
    private void ShowPanel()
    {
        isPanelQueued = false;
        if (viewModel.IsPanelOpen)
        {
            (PanelTitle.Text, PanelMessage.Text, PanelContent.Content) = (viewModel.PanelTitle ?? "", viewModel.Message ?? "", viewModel.Panel);
            PinArea.Visibility = viewModel.IsAddingPin ? Visibility.Visible : Visibility.Collapsed;
            if (isPanelShown)
                return;
            isPanelShown = true;
            if (PanelClip.Visibility != Visibility.Visible)
                Put(PanelSlide, Away(PanelWidth));
            PanelClip.Visibility = Visibility.Visible;
            Move(PanelSlide, 0, null);
        }
        else if (isPanelShown)
        {
            isPanelShown = false;
            Move(PanelSlide, Away(PanelWidth), () =>
            {
                if (isPanelShown)
                    return;
                PanelClip.Visibility = Visibility.Collapsed;
                PanelContent.Content = null;
            });
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ToolbarViewModel.Panel) or nameof(ToolbarViewModel.PanelTitle) or nameof(ToolbarViewModel.Message) or nameof(ToolbarViewModel.IsAddingPin)
            && !isPanelQueued)
        {
            isPanelQueued = true;
            Dispatcher.BeginInvoke(ShowPanel, System.Windows.Threading.DispatcherPriority.Send);
        }

        if (e.PropertyName == nameof(ToolbarViewModel.IsAddingPin) && viewModel.IsAddingPin)
            Dispatcher.BeginInvoke(NewPinBox.Focus, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void TakeFocus()
    {
        if (IsActive)
            return;
        SetStyle(NativeMethods.WsExNoActivate, false);
        Activate();
        NativeMethods.SetForegroundWindow(handle);
    }

    private void SetStyle(int flag, bool on)
    {
        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle, on ? style | (nint)flag : style & ~(nint)flag);
    }

    private static StripItem ItemOf(object sender) => (StripItem)((FrameworkElement)sender).DataContext;

    private void OnItemClick(object sender, RoutedEventArgs e)
    {
        var item = ItemOf(sender);
        if (item.Pin is null)
            viewModel.ActivateApp(item.Id);
        else
            viewModel.ActivatePin(item.Id);
    }

    private void OnItemMenu(object sender, ContextMenuEventArgs e)
    {
        var button = (Button)sender;
        var item = ItemOf(sender);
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

        menu.PlacementTarget = button;
        menu.Placement = side == Side.Left ? PlacementMode.Right : PlacementMode.Left;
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
        if (Math.Abs(moved.Y) > SystemParameters.MinimumVerticalDragDistance * 2)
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
            viewModel.MovePin(id, PinIndexAt(e.GetPosition(PinItems).Y));
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            foreach (var file in files)
                viewModel.AddPin(file);
        else if (e.Data.GetData(DataFormats.UnicodeText) is string text)
            viewModel.AddPin(text);
    }

    private int PinIndexAt(double y) =>
        viewModel.Pins.Count == 0 ? 0 : (int)Math.Floor(Math.Max(0, y) / (PinItems.ActualHeight / viewModel.Pins.Count));
}

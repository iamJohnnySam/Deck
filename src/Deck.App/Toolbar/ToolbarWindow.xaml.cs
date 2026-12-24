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
    private const string PinFormat = "Deck.Pin";

    private readonly ToolbarViewModel viewModel;
    private readonly LiveSettings<AppearanceSettings> appearance;
    private readonly nint handle;
    private readonly MenuHold menuHold;
    private MonitorInfo? monitor;
    private Side side;
    private Point pressedAt;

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
            if (monitor is null || !NativeMethods.GetWindowRect(handle, out var r))
                return default;
            return side == Side.Left
                ? new(monitor.Bounds.X, r.Top, r.Right - monitor.Bounds.X, r.Bottom - r.Top)
                : new(r.Left, r.Top, monitor.Bounds.Right - r.Left, r.Bottom - r.Top);
        }
    }

    public void Show(MonitorInfo monitor, Side side, bool takeFocus)
    {
        (this.monitor, this.side) = (monitor, side);
        DockPanel.SetDock(Strip, side == Side.Left ? Dock.Left : Dock.Right);
        Place();
        Show();
        Place();
        SlideIn();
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
        Hide();
        SetStyle(NativeMethods.WsExNoActivate, true);
        viewModel.ClosePanel();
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
        Root().Opacity = appearance.Current.Opacity;
        var width = appearance.Current.IconSize + 32 + (viewModel.IsPanelOpen ? PanelWidth : 0);
        var area = monitor.WorkArea;
        var pixels = Math.Min((int)Math.Ceiling(width * monitor.Scale), area.Width);
        NativeMethods.SetWindowPos(handle, NativeMethods.HwndTopmost,
            side == Side.Left ? area.X : area.Right - pixels, area.Y, pixels, area.Height, NativeMethods.SwpNoActivate);
    }

    private FrameworkElement Root() => Slider;

    private void SlideIn()
    {
        if (!SystemParameters.ClientAreaAnimation)
            return;
        var from = side == Side.Left ? -Strip.ActualWidth : Strip.ActualWidth;
        Slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ToolbarViewModel.IsPanelOpen))
            Place();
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

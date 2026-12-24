using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using Deck.App.Platform;
using Deck.Core.Edge;
using Deck.Core.Notes;

namespace Deck.App.Notes;

/// <summary>The reminders that are due, in a corner of the main screen until each is answered. It never takes keyboard focus.</summary>
public sealed partial class ReminderCard : Window
{
    public static readonly DependencyProperty SnoozeTextProperty = DependencyProperty.Register(nameof(SnoozeText), typeof(string), typeof(ReminderCard));

    private readonly NotesApp app;
    private readonly nint handle;
    private MonitorInfo? monitor;
    private Side side;

    public ReminderCard(NotesApp app)
    {
        this.app = app;
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        InitializeComponent();
        handle = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle,
            NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle) | NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate);
        SizeChanged += (_, _) => Place();
    }

    public string SnoozeText
    {
        get => (string)GetValue(SnoozeTextProperty);
        set => SetValue(SnoozeTextProperty, value);
    }

    /// <summary>Goes in the bottom corner away from the toolbar. With canShow false, or nothing due, it hides.</summary>
    public void Show(bool canShow, MonitorInfo? monitor, Side toolbar)
    {
        (this.monitor, side) = (monitor, toolbar);
        if (!canShow || monitor is null || app.Due.Count == 0)
        {
            Hide();
            return;
        }

        var minutes = app.SnoozeTime.TotalMinutes;
        SnoozeText = minutes == 1 ? "In 1 minute" : $"In {minutes:0} minutes";
        if (!ReferenceEquals(Reminders.ItemsSource, app.Due))
            Reminders.ItemsSource = app.Due;
        if (IsVisible)
            return;
        Show();
        Place();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel = true;
    }

    private void Place()
    {
        if (monitor is null || !NativeMethods.GetWindowRect(handle, out var r))
            return;
        var gap = (int)(12 * monitor.Scale);
        var area = monitor.WorkArea;
        NativeMethods.SetWindowPos(handle, NativeMethods.HwndTopmost,
            side == Side.Left ? area.Right - (r.Right - r.Left) - gap : area.X + gap, area.Bottom - (r.Bottom - r.Top) - gap, 0, 0,
            NativeMethods.SwpNoActivate | NativeMethods.SwpNoSize);
    }

    private static string IdOf(object sender) => ((Note)((FrameworkElement)sender).DataContext).Id;

    private void OnDone(object sender, RoutedEventArgs e) => app.Done(IdOf(sender));
    private void OnSnooze(object sender, RoutedEventArgs e) => app.Snooze(IdOf(sender));
    private void OnTomorrow(object sender, RoutedEventArgs e) => app.SnoozeUntilTomorrow(IdOf(sender));
    private void OnOpen(object sender, RoutedEventArgs e) => app.Open(IdOf(sender), true);
}

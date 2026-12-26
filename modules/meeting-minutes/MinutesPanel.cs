using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Deck.Modules.MeetingMinutes;

/// <summary>The panel in the toolbar: a new meeting, and the recent ones.</summary>
public sealed class MinutesPanel : StackPanel
{
    private readonly MeetingMinutes app;
    private readonly StackPanel recent = new();

    public MinutesPanel(MeetingMinutes app)
    {
        this.app = app;
        Width = 300;
        var name = Box("Meeting name", "");
        var date = new DatePicker { SelectedDate = DateTime.Today, Margin = new(0, 0, 0, 8) };
        AutomationProperties.SetName(date, "Date");
        var now = DateTime.Now;
        var start = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute < 30 ? 0 : 30, 0);
        var from = Box("Starts at", start.ToString("HH:mm"));
        var to = Box("Ends at", start.AddHours(1).ToString("HH:mm"));
        var fullDay = new CheckBox { Content = "Full day", Margin = new(0, 0, 0, 8) };
        var times = new Grid { Margin = new(0, 0, 0, 8) };
        times.ColumnDefinitions.Add(new());
        times.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        times.ColumnDefinitions.Add(new());
        (from.Margin, to.Margin) = (new(0), new(0));
        var dash = Label("to");
        dash.Margin = new(8, 0, 8, 0);
        dash.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(dash, 1);
        Grid.SetColumn(to, 2);
        times.Children.Add(from);
        times.Children.Add(dash);
        times.Children.Add(to);
        fullDay.Checked += (_, _) => times.IsEnabled = false;
        fullDay.Unchecked += (_, _) => times.IsEnabled = true;

        var problem = Label("");
        var go = new Button { Content = "Start minutes", HorizontalAlignment = HorizontalAlignment.Left, Padding = new(14, 6, 14, 6), Margin = new(0, 4, 0, 4) };
        go.SetResourceReference(StyleProperty, "AccentButtonStyle");
        go.Click += (_, _) =>
        {
            var day = DateOnly.FromDateTime(date.SelectedDate ?? DateTime.Today);
            if (MinutesForm.Make(name.Text, day, fullDay.IsChecked == true, from.Text, to.Text, out var why) is not { } meeting)
            {
                problem.Text = why;
                return;
            }

            problem.Text = "";
            name.Text = "";
            app.Start(meeting);
            ShowRecent();
        };

        foreach (var part in new UIElement[] { Label("Meeting"), name, Label("Date"), date, fullDay, times, go, problem, Label("Recent"), recent })
            Children.Add(part);
        Loaded += (_, _) => ShowRecent();
    }

    private void ShowRecent()
    {
        recent.Children.Clear();
        var meetings = app.Recent();
        if (meetings.Count == 0)
            recent.Children.Add(Label("Minutes you take appear here.", muted: true));
        foreach (var (file, name, when) in meetings)
        {
            var text = new StackPanel();
            text.Children.Add(Label(name));
            text.Children.Add(Label(when, muted: true));
            var open = new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new(8, 4, 8, 4), Margin = new(0, 0, 0, 4), Background = null, BorderThickness = new(0) };
            AutomationProperties.SetName(open, $"{name}, {when}");
            open.Click += (_, _) => app.Open(file);
            recent.Children.Add(open);
        }
    }

    private static TextBox Box(string name, string text)
    {
        var box = new TextBox { Text = text, Margin = new(0, 0, 0, 8), Padding = new(4) };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static TextBlock Label(string text, bool muted = false)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 4) };
        label.SetResourceReference(TextBlock.ForegroundProperty, muted ? "Muted" : "Ink");
        return label;
    }
}

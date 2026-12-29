using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Deck.Modules.Ssh;

/// <summary>The panel in the toolbar: the saved sessions, each opened with a click, and the form to add or change one.</summary>
public sealed class SshPanel : StackPanel
{
    private readonly SshSessions app;
    private readonly StackPanel list = new();
    private readonly StackPanel form = new() { Visibility = Visibility.Collapsed };
    private readonly Button add = new() { Content = "New session", HorizontalAlignment = HorizontalAlignment.Left, Padding = new(14, 6, 14, 6), Margin = new(0, 0, 0, 8) };
    private readonly TextBlock problem = Label("");
    private readonly TextBlock formTitle = Label("");
    private readonly TextBox name = Box("Name");
    private readonly TextBox host = Box("Host");
    private readonly TextBox port = Box("Port");
    private readonly TextBox user = Box("User name");
    private readonly PasswordBox password = new() { Margin = new(0, 0, 0, 2), Padding = new(4) };
    private readonly TextBlock passwordNote = Label("", muted: true);
    private readonly TextBox key = Box("Key file");
    private SshSession? editing;

    public SshPanel(SshSessions app)
    {
        this.app = app;
        Width = 300;
        AutomationProperties.SetName(password, "Password");
        add.SetResourceReference(StyleProperty, "AccentButtonStyle");
        add.Click += (_, _) => Edit(null);

        var browse = new Button { Content = "Browse...", Padding = new(10, 4, 10, 4), Margin = new(6, 0, 0, 8) };
        browse.Click += (_, _) =>
        {
            var pick = new OpenFileDialog { Title = "Private key file", InitialDirectory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh") };
            if (pick.ShowDialog() == true)
                key.Text = pick.FileName;
        };
        var keyRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        keyRow.Children.Add(browse);
        keyRow.Children.Add(key);

        var save = new Button { Content = "Save", Padding = new(14, 6, 14, 6) };
        save.SetResourceReference(StyleProperty, "AccentButtonStyle");
        save.Click += (_, _) => Save();
        var cancel = new Button { Content = "Cancel", Padding = new(14, 6, 14, 6), Margin = new(6, 0, 0, 0) };
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 4, 0, 12) };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);

        foreach (var part in new UIElement[]
        {
            formTitle, Label("Name"), name, Label("Host"), host, Label("Port"), port, Label("User name"), user,
            Label("Password"), password, passwordNote, Label("Key file (optional)"), keyRow, buttons,
        })
            form.Children.Add(part);

        foreach (var part in new UIElement[] { add, form, problem, list })
            Children.Add(part);
        Loaded += (_, _) => Show();
    }

    /// <summary>Reads the sessions again each time, as they may have come from another PC.</summary>
    private void Show()
    {
        list.Children.Clear();
        var sessions = app.All();
        if (sessions.Count == 0)
            list.Children.Add(Label("Sessions you save appear here. Click one to open it, signed in.", muted: true));
        foreach (var session in sessions)
        {
            var text = new StackPanel();
            text.Children.Add(Label(session.Name));
            text.Children.Add(Label(session.Address, muted: true));
            var open = new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new(8, 4, 8, 4), Background = Brushes.Transparent, BorderThickness = new(0) };
            AutomationProperties.SetName(open, $"Open {session.Name}, {session.Address}");
            open.Click += (_, _) => problem.Text = app.Connect(session) ?? "";

            var change = Icon("\uE70F", $"Change {session.Name}");
            change.Click += (_, _) => Edit(session);
            var delete = Icon("\uE74D", $"Delete {session.Name}");
            delete.Click += (_, _) =>
            {
                if (MessageBox.Show($"Delete the session {session.Name} and its saved password?", "SSH", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
                app.Delete(session);
                if (editing?.Id == session.Id)
                    Close();
                Show();
            };

            var row = new DockPanel { Margin = new(0, 0, 0, 4) };
            DockPanel.SetDock(delete, Dock.Right);
            DockPanel.SetDock(change, Dock.Right);
            row.Children.Add(delete);
            row.Children.Add(change);
            row.Children.Add(open);
            list.Children.Add(row);
        }
    }

    private void Edit(SshSession? session)
    {
        editing = session;
        formTitle.Text = session is null ? "New session" : $"Change {session.Name}";
        (name.Text, host.Text, port.Text, user.Text, key.Text) = session is null
            ? ("", "", "22", "", "")
            : (session.Name, session.Host, session.Port.ToString(), session.User, session.KeyFile);
        password.Clear();
        passwordNote.Text = session is not null && app.HasPassword(session)
            ? "Saved on this PC. Leave it empty to keep it."
            : "Kept in Windows Credential Manager on this PC. Leave it empty to type it each time, or to use only the key.";
        problem.Text = "";
        (form.Visibility, add.Visibility) = (Visibility.Visible, Visibility.Collapsed);
        name.Focus();
    }

    private void Save()
    {
        if (SshSession.Make(editing?.Id, name.Text, host.Text, port.Text, user.Text, key.Text, out var why) is not { } session)
        {
            problem.Text = why;
            return;
        }

        app.Save(session, password.Password);
        Close();
        Show();
    }

    private void Close()
    {
        editing = null;
        password.Clear();
        problem.Text = "";
        (form.Visibility, add.Visibility) = (Visibility.Collapsed, Visibility.Visible);
    }

    private static Button Icon(string glyph, string name)
    {
        var button = new Button { Content = glyph, FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), Padding = new(8), Background = Brushes.Transparent, BorderThickness = new(0), ToolTip = name, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static TextBox Box(string name)
    {
        var box = new TextBox { Margin = new(0, 0, 0, 8), Padding = new(4) };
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

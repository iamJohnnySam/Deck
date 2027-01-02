using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Deck.Modules.RemoteAccess;

/// <summary>Connects to another PC, browses the folders it shares, and pulls or pushes files.</summary>
public sealed class RemoteWindow : Window
{
    private readonly RemoteAccess app;
    private readonly ListBox pcs = new() { Height = 90, Margin = new(0, 4, 0, 8) };
    private readonly ListBox files = new() { SelectionMode = SelectionMode.Extended };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 8) };
    private readonly TextBlock where = new() { FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 4) };
    private readonly TextBox destination = new() { Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") };
    private readonly ObservableCollection<Transfer> transfers = [];
    private readonly CancellationTokenSource closing = new();
    private Connection? connection;
    private Outgoing? link;
    private string path = "";

    private sealed record Pc(int Issue, string Name);

    private sealed class Transfer(string name) : System.ComponentModel.INotifyPropertyChanged
    {
        public string Name { get; } = name;
        public CancellationTokenSource Cancel { get; } = new();
        public string State { get; set => (field, _) = (value, Raise()); } = "Waiting";
        public double Percent { get; set => (field, _) = (value, Raise()); }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        private bool Raise()
        {
            PropertyChanged?.Invoke(this, new(null));
            return true;
        }
    }

    public RemoteWindow(RemoteAccess app)
    {
        this.app = app;
        Title = "Remote access";
        Width = 620;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        var connect = Accent("Connect");
        connect.Click += async (_, _) => await ConnectAsync();
        var up = Plain("Up");
        up.Click += async (_, _) => await OpenAsync(path.Contains('/') ? path[..path.LastIndexOf('/')] : "");
        var pull = Accent("Pull");
        pull.Click += async (_, _) => await PullAsync();
        var push = Plain("Push...");
        push.Click += async (_, _) => await PushAsync();
        var change = Plain("Change...");
        change.Click += (_, _) =>
        {
            var pick = new OpenFolderDialog { InitialDirectory = destination.Text };
            if (pick.ShowDialog(this) == true)
                destination.Text = pick.FolderName;
        };
        files.MouseDoubleClick += async (_, _) =>
        {
            if (files.SelectedItem is Entry { IsFolder: true } folder)
                await OpenAsync(path.Length == 0 ? folder.Name : $"{path}/{folder.Name}");
        };
        files.DisplayMemberPath = nameof(Entry.Name);

        var list = new ItemsControl { ItemsSource = transfers };
        list.ItemTemplate = TransferTemplate();

        var buttons = Row(up, pull, push);
        var save = new DockPanel { Margin = new(0, 8, 0, 8) };
        DockPanel.SetDock(change, Dock.Right);
        change.Margin = new(8, 0, 0, 0);
        save.Children.Add(change);
        save.Children.Add(destination);

        var page = new DockPanel { Margin = new(16) };
        foreach (var (part, dock) in new (UIElement, Dock)[]
        {
            (Text("Other PCs"), Dock.Top), (pcs, Dock.Top), (Row(connect), Dock.Top), (status, Dock.Top), (where, Dock.Top),
            (list, Dock.Bottom), (Text("Transfers"), Dock.Bottom), (save, Dock.Bottom), (Text("Pull into"), Dock.Bottom), (buttons, Dock.Bottom),
        })
        {
            DockPanel.SetDock(part, dock);
            page.Children.Add(part);
        }

        page.Children.Add(files);
        Content = page;
        Loaded += async (_, _) => await FindPcsAsync();
        Closed += async (_, _) =>
        {
            await closing.CancelAsync();
            foreach (var transfer in transfers)
                await transfer.Cancel.CancelAsync();
            if (link is not null)
                await link.DisposeAsync();
        };
    }

    private async Task FindPcsAsync()
    {
        connection = app.MakeConnection(out var problem);
        if (connection is null)
        {
            status.Text = problem;
            return;
        }

        try
        {
            status.Text = "Looking for other PCs...";
            var found = await connection.OthersAsync(closing.Token);
            pcs.ItemsSource = found.Select(p => new Pc(p.Issue, p.Name)).ToList();
            pcs.DisplayMemberPath = nameof(Pc.Name);
            status.Text = found.Count == 0 ? "No other PC has switched on Accept connections yet." : "";
        }
        catch (RemoteException e)
        {
            status.Text = e.Message;
        }
    }

    private async Task ConnectAsync()
    {
        if (connection is null || pcs.SelectedItem is not Pc(var issue, var name))
        {
            status.Text = connection is null ? status.Text : "Choose a PC first.";
            return;
        }

        try
        {
            if (link is not null)
                await link.DisposeAsync();
            link = null;
            status.Text = $"Connecting to {name}...";
            link = await connection.ConnectAsync(issue, app.IceServersJson(), closing.Token);
            var made = link;
            made.Closed += () => Dispatcher.InvokeAsync(async () =>
            {
                status.Text = $"The link to {name} closed.";
                if (link == made)
                    link = null;
                await made.DisposeAsync();
            });
            status.Text = $"Connected to {name}";
            await OpenAsync("");
        }
        catch (RemoteException e)
        {
            status.Text = e.Message;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task OpenAsync(string folder)
    {
        if (link is null)
            return;
        try
        {
            files.ItemsSource = await link.Files.ListAsync(folder, closing.Token);
            path = folder;
            where.Text = folder.Length == 0 ? "Shared folders" : folder;
        }
        catch (RemoteException e)
        {
            status.Text = e.Message;
        }
    }

    private async Task PullAsync()
    {
        if (link is null || path.Length == 0)
            return;
        foreach (var file in files.SelectedItems.OfType<Entry>().Where(e => !e.IsFolder).ToList())
            await RunAsync(file.Name, file.Size, (progress, ct) => link.Files.PullAsync($"{path}/{file.Name}", FreeName(destination.Text, file.Name), progress, ct));
    }

    private async Task PushAsync()
    {
        if (link is null || path.Length == 0)
        {
            status.Text = "Open a shared folder first.";
            return;
        }

        var pick = new OpenFileDialog { Multiselect = true, Title = "Push files to " + path };
        if (pick.ShowDialog(this) != true)
            return;
        var into = path;
        foreach (var file in pick.FileNames)
            await RunAsync(Path.GetFileName(file), new FileInfo(file).Length, (progress, ct) => link.Files.PushAsync(file, $"{into}/{Path.GetFileName(file)}", progress, ct));
        await OpenAsync(into);
    }

    private async Task RunAsync(string name, long size, Func<IProgress<long>, CancellationToken, Task> work)
    {
        var transfer = new Transfer(name);
        transfers.Insert(0, transfer);
        try
        {
            transfer.State = "Moving";
            await work(new Progress<long>(done => transfer.Percent = size == 0 ? 100 : done * 100.0 / size), transfer.Cancel.Token);
            (transfer.Percent, transfer.State) = (100, "Done");
        }
        catch (OperationCanceledException)
        {
            transfer.State = "Cancelled";
        }
        catch (Exception e) when (e is RemoteException or IOException or UnauthorizedAccessException)
        {
            transfer.State = e.Message;
        }
    }

    /// <summary>A name in the folder that nothing has, so a pull never replaces a file that is there.</summary>
    public static string FreeName(string folder, string name)
    {
        // The name comes from the other PC, so it may only ever be a plain name inside this folder.
        if (name is "" or "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Path.GetFileName(name) != name || name != name.TrimEnd(' ', '.'))
            throw new RemoteException("The other PC sent a file name that is not allowed.");
        var file = Path.Combine(folder, name);
        for (var n = 2; File.Exists(file) || File.Exists(file + ".part"); n++)
            file = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}");
        return file;
    }

    private static DataTemplate TransferTemplate()
    {
        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.SetValue(MarginProperty, new Thickness(0, 2, 0, 2));
        var cancel = new FrameworkElementFactory(typeof(Button));
        cancel.SetValue(ContentProperty, "Cancel");
        cancel.SetValue(DockPanel.DockProperty, Dock.Right);
        cancel.SetValue(MarginProperty, new Thickness(8, 0, 0, 0));
        cancel.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, _) => ((Transfer)((Button)sender).DataContext).Cancel.Cancel()));
        var bar = new FrameworkElementFactory(typeof(ProgressBar));
        bar.SetValue(DockPanel.DockProperty, Dock.Right);
        bar.SetValue(WidthProperty, 120.0);
        bar.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new System.Windows.Data.Binding(nameof(Transfer.Percent)));
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.MultiBinding
        {
            StringFormat = "{0}: {1}",
            Bindings = { new System.Windows.Data.Binding(nameof(Transfer.Name)), new System.Windows.Data.Binding(nameof(Transfer.State)) },
        });
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        row.AppendChild(cancel);
        row.AppendChild(bar);
        row.AppendChild(text);
        return new DataTemplate { VisualTree = row };
    }

    private static TextBlock Text(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new(0, 8, 0, 0) };

    private static Button Accent(string text)
    {
        var button = Plain(text);
        button.SetResourceReference(StyleProperty, "AccentButtonStyle");
        return button;
    }

    private static Button Plain(string text) => new() { Content = text, Padding = new(14, 6, 14, 6), Margin = new(0, 0, 8, 0) };

    private static StackPanel Row(params UIElement[] parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 8, 0, 0) };
        foreach (var part in parts)
            row.Children.Add(part);
        return row;
    }
}

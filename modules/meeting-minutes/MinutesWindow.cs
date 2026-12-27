using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Deck.Modules.MeetingMinutes;

/// <summary>One meeting's minutes. It saves itself a second after the last change, and when it closes.</summary>
public sealed class MinutesWindow : Window
{
    private readonly string file;
    private readonly string folder;
    private readonly Meeting meeting;
    private readonly RichTextBox box;
    private readonly DispatcherTimer saveSoon;
    private readonly Dictionary<BitmapSource, string> savedPictures = [];
    private readonly TextBlock status;
    private bool isChanged;

    public MinutesWindow(string file)
    {
        this.file = file;
        folder = Path.GetDirectoryName(file)!;
        var (read, lines) = File.Exists(file) ? MinutesMarkdown.Read(File.ReadAllText(file)) : (null, []);
        meeting = read ?? MeetingOf(file);
        (Title, Width, Height, MinWidth, MinHeight) = ($"{meeting.Name}, minutes", 760, 680, 420, 320);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        box = new RichTextBox
        {
            Document = MinutesDocument.ToDocument(lines, folder),
            AcceptsTab = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new(12),
            FontSize = 14,
        };
        box.Document.PagePadding = new(0);
        SpellCheck.SetIsEnabled(box, true);
        AutomationProperties.SetName(box, "Minutes");
        DataObject.AddPastingHandler(box, OnPaste);
        box.PreviewKeyDown += OnKey;

        saveSoon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        saveSoon.Tick += (_, _) => Save();
        box.TextChanged += (_, _) => Changed();

        status = new TextBlock { Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 0, 0) };
        var head = new StackPanel { Margin = new(16, 12, 16, 4) };
        head.Children.Add(new TextBlock { Text = meeting.Name, FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        head.Children.Add(new TextBlock { Text = meeting.When, Foreground = Brushes.Gray, Margin = new(0, 2, 0, 0) });

        var tools = new WrapPanel { Margin = new(12, 4, 12, 4) };
        tools.Children.Add(Tool("\uE8DD", "Bold (Ctrl+B)", EditingCommands.ToggleBold));
        tools.Children.Add(Tool("\uE8DB", "Italic (Ctrl+I)", EditingCommands.ToggleItalic));
        tools.Children.Add(Tool("\uE8DC", "Underline (Ctrl+U)", EditingCommands.ToggleUnderline));
        tools.Children.Add(Tool("\uEDE0", "Strikethrough (Ctrl+T)", Strike));
        tools.Children.Add(Tool("\uE8FD", "Bullets (Ctrl+Shift+L)", EditingCommands.ToggleBullets));
        tools.Children.Add(Tool("\uE8D2", "Heading (Ctrl+H)", Heading));
        tools.Children.Add(Tool("\uEB9F", "Picture... (or paste one)", ChoosePicture));
        tools.Children.Add(status);

        var layout = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(tools, Dock.Top);
        layout.Children.Add(head);
        layout.Children.Add(tools);
        layout.Children.Add(box);
        Content = layout;
        Loaded += (_, _) =>
        {
            box.Focus();
            box.CaretPosition = box.Document.ContentEnd;
        };
    }

    /// <summary>The meeting a minutes file is for, from its first lines, or from its name when those are not Deck's.</summary>
    public static Meeting MeetingOf(string file)
    {
        try
        {
            if (MinutesMarkdown.Read(string.Join('\n', File.ReadLines(file).Take(4))).Meeting is { } meeting)
                return meeting;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }

        return new(Path.GetFileNameWithoutExtension(file), DateOnly.FromDateTime(File.GetLastWriteTime(file)), null, null);
    }

    /// <summary>Only changed minutes are saved, so opening other markdown and closing it leaves it as it was.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!Save(out var problem) && MessageBox.Show(this, $"These minutes could not be saved. ({problem})\n\nClose them anyway, and lose what was not saved?",
                meeting.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            e.Cancel = true;
        base.OnClosing(e);
    }

    private void Changed()
    {
        isChanged = true;
        saveSoon.Stop();
        saveSoon.Start();
    }

    private void Save() => Save(out _);

    private bool Save(out string? problem)
    {
        saveSoon.Stop();
        problem = null;
        if (!isChanged)
            return true;
        try
        {
            var text = MinutesMarkdown.Write(meeting, MinutesDocument.FromDocument(box.Document, SavePicture));
            var temporary = file + ".saving";
            File.WriteAllText(temporary, text);
            File.Move(temporary, file, overwrite: true);
            status.Text = $"Saved {DateTime.Now:HH:mm}";
            isChanged = false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = e.Message;
            status.Text = $"Not saved: {e.Message}";
            return false;
        }
    }

    private string? SavePicture(BitmapSource picture)
    {
        if (savedPictures.TryGetValue(picture, out var known))
            return known;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        var target = NewPicture(".png");
        using (var stream = File.Create(target))
            encoder.Save(stream);
        return savedPictures[picture] = Relative(target);
    }

    private string NewPicture(string extension)
    {
        var pictures = MinutesMarkdown.FilesFolder(file);
        Directory.CreateDirectory(pictures);
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(pictures, $"image-{n}{extension}");
            if (!File.Exists(path))
                return path;
        }
    }

    private string Relative(string path) => Path.GetRelativePath(folder, path).Replace('\\', '/');

    private void ChoosePicture()
    {
        var dialog = new OpenFileDialog { Title = "Choose a picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp" };
        if (dialog.ShowDialog(this) != true)
            return;
        var target = NewPicture(Path.GetExtension(dialog.FileName).ToLowerInvariant());
        File.Copy(dialog.FileName, target);
        Insert(Relative(target));
    }

    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText) || !e.SourceDataObject.GetDataPresent(DataFormats.Bitmap))
            return;
        e.CancelCommand();
        if (Clipboard.GetImage() is { } picture)
            Insert(SavePicture(picture)!);
    }

    private void Insert(string relative)
    {
        var picture = new BlockUIContainer(MinutesDocument.Picture(relative, folder));
        var after = new Paragraph();
        if (box.CaretPosition.Paragraph is { } here)
        {
            here.SiblingBlocks.InsertAfter(here, picture);
            picture.SiblingBlocks!.InsertAfter(picture, after);
        }
        else
        {
            box.Document.Blocks.Add(picture);
            box.Document.Blocks.Add(after);
        }

        box.CaretPosition = after.ContentStart;
        isChanged = true;
        Save();
    }

    private void Strike()
    {
        var selection = box.Selection;
        var now = selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection ?? [];
        var isStruck = now.Any(d => d.Location == TextDecorationLocation.Strikethrough);
        var next = new TextDecorationCollection(now.Where(d => d.Location != TextDecorationLocation.Strikethrough));
        if (!isStruck)
            next.Add(TextDecorations.Strikethrough);
        selection.ApplyPropertyValue(Inline.TextDecorationsProperty, next);
    }

    private void Heading()
    {
        if (box.CaretPosition.Paragraph is { } paragraph)
            MinutesDocument.MakeHeading(paragraph, !MinutesDocument.HeadingTag.Equals(paragraph.Tag));
        Changed();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
            return;
        if (e.Key == Key.T)
            Strike();
        else if (e.Key == Key.H)
            Heading();
        else
            return;
        e.Handled = true;
    }

    private Button Tool(string glyph, string tip, ICommand command)
    {
        var button = Tool(glyph, tip, () => { });
        (button.Command, button.CommandTarget) = (command, box);
        return button;
    }

    private Button Tool(string glyph, string tip, Action act)
    {
        var button = new Button
        {
            Content = glyph, FontFamily = new("Segoe MDL2 Assets"), FontSize = 15, Width = 34, Height = 30, Margin = new(0, 0, 4, 0),
            ToolTip = tip, Focusable = false, Background = Brushes.Transparent, BorderThickness = new(0),
        };
        AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => act();
        return button;
    }
}

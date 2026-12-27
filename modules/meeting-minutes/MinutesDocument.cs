using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Deck.App.Notes;
using Deck.Core.Notes;

namespace Deck.Modules.MeetingMinutes;

/// <summary>Minutes as the document being edited, and back. Images keep the file they came from in their Tag.</summary>
public static class MinutesDocument
{
    public const string HeadingTag = "heading";

    public static FlowDocument ToDocument(IReadOnlyList<MinuteLine> lines, string minutesFolder)
    {
        // A document does not take the font of its window: it would be Georgia.
        var document = new FlowDocument { PagePadding = new(0), FontFamily = new("Segoe UI Variable Text, Segoe UI") };
        List<List> open = [];
        foreach (var line in lines)
        {
            Block block = line.Image is { } image ? new BlockUIContainer(Picture(image, minutesFolder)) : Text(line);
            var depth = line.Image is null ? Math.Clamp(line.Bullet, 0, open.Count + 1) : 0;
            open.RemoveRange(Math.Min(depth, open.Count), Math.Max(0, open.Count - depth));
            if (depth == 0)
            {
                document.Blocks.Add(block);
                continue;
            }

            if (open.Count < depth)
            {
                var list = new List { MarkerStyle = TextMarkerStyle.Disc, Margin = new(0, 2, 0, 2), Padding = new(20, 0, 0, 0) };
                if (open.Count == 0)
                    document.Blocks.Add(list);
                else
                    open[^1].ListItems.LastListItem!.Blocks.Add(list);
                open.Add(list);
            }

            var item = new ListItem();
            item.Blocks.Add(block);
            open[^1].ListItems.Add(item);
        }

        return document;
    }

    /// <param name="save">Saves a picture that has no file yet, such as a pasted one, and gives its path relative to the minutes.</param>
    public static List<MinuteLine> FromDocument(FlowDocument document, Func<BitmapSource, string?> save)
    {
        List<MinuteLine> lines = [];
        Read(document.Blocks, 0);
        return lines;

        void Read(IEnumerable<Block> blocks, int depth)
        {
            foreach (var block in blocks)
            {
                switch (block)
                {
                    case Paragraph paragraph:
                        var parts = NoteText.PartsOf(paragraph);
                        var isHeading = HeadingTag.Equals(paragraph.Tag);
                        if (parts.Count > 0 || !paragraph.Inlines.OfType<InlineUIContainer>().Any())
                            lines.Add(isHeading ? new([.. parts.Select(p => p with { Bold = false })], Heading: 2) : new(parts, depth));
                        foreach (var inline in paragraph.Inlines.OfType<InlineUIContainer>())
                            Add(inline.Child);
                        break;
                    case List list:
                        foreach (var item in list.ListItems)
                            Read(item.Blocks, depth + 1);
                        break;
                    case Section section:
                        Read(section.Blocks, depth);
                        break;
                    case BlockUIContainer container:
                        Add(container.Child);
                        break;
                }
            }
        }

        void Add(UIElement? child)
        {
            var path = child switch
            {
                FrameworkElement { Tag: string file } => file,
                Image { Source: BitmapSource picture } => save(picture),
                _ => null,
            };
            if (path is not null)
                lines.Add(new([], Image: path));
        }
    }

    /// <summary>A paragraph with the heading look. The tag, not the look, is what makes it a heading.</summary>
    public static void MakeHeading(Paragraph paragraph, bool on)
    {
        paragraph.Tag = on ? HeadingTag : null;
        if (on)
            (paragraph.FontSize, paragraph.FontWeight, paragraph.Margin) = (18, FontWeights.SemiBold, new(0, 10, 0, 4));
        else
        {
            paragraph.ClearValue(TextElement.FontSizeProperty);
            paragraph.ClearValue(TextElement.FontWeightProperty);
            paragraph.ClearValue(Block.MarginProperty);
        }
    }

    public static FrameworkElement Picture(string relativePath, string minutesFolder)
    {
        try
        {
            var image = new BitmapImage();
            using (var stream = File.OpenRead(Path.Combine(minutesFolder, relativePath)))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
            }

            image.Freeze();
            return new Image { Source = image, Tag = relativePath, Stretch = Stretch.Uniform, MaxWidth = Math.Min(image.PixelWidth, 640), HorizontalAlignment = HorizontalAlignment.Left };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // Kept in its place, so the minutes still point to it when they are saved.
            return new TextBlock { Text = $"Picture not found: {relativePath}", Tag = relativePath, Foreground = Brushes.Gray };
        }
    }

    private static Paragraph Text(MinuteLine line)
    {
        var paragraph = new Paragraph { Margin = new(0, 2, 0, 2) };
        paragraph.Inlines.AddRange(line.Parts.SelectMany(NoteText.ToInlines));
        if (line.Heading > 0)
            MakeHeading(paragraph, true);
        return paragraph;
    }
}

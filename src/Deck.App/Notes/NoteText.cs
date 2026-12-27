using System.Windows;
using System.Windows.Documents;
using Deck.Core.Notes;

namespace Deck.App.Notes;

/// <summary>Turns a note's text into a document that can be edited, and back.</summary>
public static class NoteText
{
    public static FlowDocument ToDocument(IReadOnlyList<TextLine> lines)
    {
        var document = new FlowDocument { PagePadding = new(0) };
        List<List> open = [];
        foreach (var line in lines)
        {
            var paragraph = new Paragraph { Margin = new(0) };
            paragraph.Inlines.AddRange(line.Parts.SelectMany(ToInlines));
            var depth = Math.Clamp(line.Bullet, 0, open.Count + 1);
            open.RemoveRange(Math.Min(depth, open.Count), Math.Max(0, open.Count - depth));
            if (depth == 0)
            {
                document.Blocks.Add(paragraph);
                continue;
            }

            if (open.Count < depth)
            {
                var list = new List { MarkerStyle = TextMarkerStyle.Disc, Margin = new(0), Padding = new(20, 0, 0, 0) };
                if (open.Count == 0)
                    document.Blocks.Add(list);
                else
                    open[^1].ListItems.LastListItem!.Blocks.Add(list);
                open.Add(list);
            }

            open[^1].ListItems.Add(new ListItem(paragraph));
        }

        return document;
    }

    public static List<TextLine> FromDocument(FlowDocument document)
    {
        List<TextLine> lines = [];
        Read(document.Blocks, 0);
        return lines is [{ Parts.Count: 0 }] ? [] : lines;

        void Read(IEnumerable<Block> blocks, int depth)
        {
            foreach (var block in blocks)
            {
                switch (block)
                {
                    case Paragraph paragraph:
                        lines.Add(new(PartsOf(paragraph), depth));
                        break;
                    case List list:
                        foreach (var item in list.ListItems)
                            Read(item.Blocks, depth + 1);
                        break;
                    case Section section:
                        Read(section.Blocks, depth);
                        break;
                }
            }
        }
    }

    /// <summary>A paragraph's text with its styles, for other apps that edit styled text.</summary>
    public static List<TextPart> PartsOf(Paragraph paragraph)
    {
        List<TextPart> parts = [];
        Collect(paragraph.Inlines, false, false, parts);
        return parts;
    }

    // Underline and strikethrough belong to an element and all inside it, while bold and italic are inherited.
    private static void Collect(IEnumerable<Inline> inlines, bool underline, bool strike, List<TextPart> parts)
    {
        foreach (var inline in inlines)
        {
            var under = underline || Has(inline, TextDecorationLocation.Underline);
            var through = strike || Has(inline, TextDecorationLocation.Strikethrough);
            if (inline is Span span)
            {
                Collect(span.Inlines, under, through, parts);
                continue;
            }

            if (inline is LineBreak && parts.Count > 0)
            {
                parts[^1] = parts[^1] with { Text = parts[^1].Text + "\n" };
                continue;
            }

            var text = inline switch { Run run => run.Text, LineBreak => "\n", _ => "" };
            if (text.Length == 0)
                continue;
            var part = new TextPart(text, inline.FontWeight >= FontWeights.SemiBold, inline.FontStyle != FontStyles.Normal, under, through);
            if (parts.Count > 0 && parts[^1] with { Text = "" } == part with { Text = "" })
                parts[^1] = part with { Text = parts[^1].Text + text };
            else
                parts.Add(part);
        }
    }

    private static bool Has(Inline inline, TextDecorationLocation location) => inline.TextDecorations?.Any(d => d.Location == location) == true;

    public static IEnumerable<Inline> ToInlines(TextPart part)
    {
        var pieces = part.Text.Split('\n');
        for (var i = 0; i < pieces.Length; i++)
        {
            if (i > 0)
                yield return new LineBreak();
            if (pieces[i].Length == 0)
                continue;
            var run = new Run(pieces[i]);
            if (part.Bold)
                run.FontWeight = FontWeights.Bold;
            if (part.Italic)
                run.FontStyle = FontStyles.Italic;
            var decorations = new TextDecorationCollection();
            if (part.Underline)
                decorations.Add(TextDecorations.Underline);
            if (part.Strike)
                decorations.Add(TextDecorations.Strikethrough);
            if (decorations.Count > 0)
                run.TextDecorations = decorations;
            yield return run;
        }
    }
}

using System.Text.Json;
using Deck.Core.Notes;
using Deck.Modules.MeetingMinutes;

namespace Deck.Modules.Tests;

public class MinutesMarkdownTests
{
    private static readonly Meeting Review = new("Design review", new(2026, 12, 26), new(10, 0), new(11, 30));

    private static readonly MinuteLine[] Lines =
    [
        new([new("Decisions")], Heading: 2),
        new([new("Plain, "), new("bold", Bold: true), new(" and "), new("all four", true, true, true, true), new(" then "), new("italic", Italic: true)]),
        new([new("First point")], Bullet: 1),
        new([new("Under it, "), new("struck", Strike: true)], Bullet: 2),
        new([new("Second point")], Bullet: 1),
        new([], Image: "2026-12-26 Design review files/image-1.png"),
        new([new("Stars * and _under_ and ~~tilde~~, <u>tags</u>, a back\\slash and [brackets]!")]),
        new([new("# not a heading")]),
        new([new("- not a bullet")]),
        new([new("Two lines\nin one paragraph", Underline: true)]),
    ];

    private static string Shape(object value) => JsonSerializer.Serialize(value);

    [Fact]
    public void Reads_back_what_it_writes()
    {
        var text = MinutesMarkdown.Write(Review, Lines);
        var (meeting, lines) = MinutesMarkdown.Read(text);
        Assert.Equal(Review, meeting);
        Assert.Equal(Shape(Lines), Shape(lines));
    }

    [Fact]
    public void Writes_markdown_people_can_read()
    {
        var text = MinutesMarkdown.Write(Review, Lines);
        Assert.StartsWith("# Design review\n\n*26 December 2026, 10:00 to 11:30*\n\n## Decisions\n\n", text, StringComparison.Ordinal);
        Assert.Contains("- First point\n  - Under it, ~~struck~~\n- Second point\n", text, StringComparison.Ordinal);
        Assert.Contains("\n![](2026-12-26%20Design%20review%20files/image-1.png)\n", text, StringComparison.Ordinal);
        Assert.Contains("**bold**", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_full_day_meeting_has_no_times()
    {
        var day = Review with { Start = null, End = null };
        var text = MinutesMarkdown.Write(day, []);
        Assert.Contains("*26 December 2026, full day*", text, StringComparison.Ordinal);
        Assert.Equal(day, MinutesMarkdown.Read(text).Meeting);
    }

    [Fact]
    public void Other_markdown_reads_as_text_with_no_meeting()
    {
        var (meeting, lines) = MinutesMarkdown.Read("Just some notes\n\nand more");
        Assert.Null(meeting);
        Assert.Equal(["Just some notes", "and more"], lines.Select(l => string.Concat(l.Parts.Select(p => p.Text))));
    }

    [Fact]
    public void Names_files_by_date_and_name_without_characters_Windows_refuses()
    {
        using var folder = new Deck.Core.Tests.TempFolder();
        var meeting = Review with { Name = "Plan: Q1/Q2?" };
        var first = MinutesMarkdown.NewFile(folder.Path, meeting);
        Assert.Equal(Path.Combine(folder.Path, "2026-12-26 Plan Q1Q2.md"), first);
        File.WriteAllText(first, "");
        Assert.Equal(Path.Combine(folder.Path, "2026-12-26 Plan Q1Q2 (2).md"), MinutesMarkdown.NewFile(folder.Path, meeting));
        Assert.Equal(Path.Combine(folder.Path, "2026-12-26 Plan Q1Q2 files"), MinutesMarkdown.FilesFolder(first));
    }

    public static TheoryData<TextPart[]> Neighbours => new()
    {
        new TextPart[] { new("a", Italic: true), new("b", Bold: true, Italic: true), new("c") },
        new TextPart[] { new("a", Bold: true, Italic: true), new("b", Italic: true), new("c", Bold: true) },
        new TextPart[] { new("a", Italic: true), new("b", Bold: true), new("c", Italic: true, Strike: true) },
    };

    [Theory]
    [MemberData(nameof(Neighbours))]
    public void Styles_side_by_side_read_back_the_same(TextPart[] parts)
    {
        MinuteLine[] lines = [new(parts)];
        var (_, back) = MinutesMarkdown.Read(MinutesMarkdown.Write(Review, lines));
        Assert.Equal(Shape(lines), Shape(back));
    }
}

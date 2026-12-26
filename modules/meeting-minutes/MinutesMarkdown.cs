using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Deck.Core.Notes;

namespace Deck.Modules.MeetingMinutes;

/// <summary>A meeting. Start and End are null for one that takes the full day.</summary>
public sealed record Meeting(string Name, DateOnly Date, TimeOnly? Start, TimeOnly? End)
{
    public string When => Date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) +
        (Start is { } from && End is { } to ? $", {Clock(from)} to {Clock(to)}" : ", full day");

    private static string Clock(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>One paragraph of minutes: text, a bullet (1 or deeper), a heading (2 or 3), or an image file relative to the minutes.</summary>
public sealed record MinuteLine(IReadOnlyList<TextPart> Parts, int Bullet = 0, int Heading = 0, string? Image = null);

/// <summary>Minutes as markdown: what Deck writes, it reads back the same. Markdown from elsewhere reads as text.</summary>
public static partial class MinutesMarkdown
{
    public static string Write(Meeting meeting, IReadOnlyList<MinuteLine> lines)
    {
        var text = new StringBuilder($"# {Escape(meeting.Name, atStart: true)}\n\n*{meeting.When}*");
        for (var i = 0; i < lines.Count; i++)
        {
            text.Append(i > 0 && lines[i].Bullet > 0 && lines[i - 1].Bullet > 0 ? "\n" : "\n\n");
            text.Append(Line(lines[i]));
        }

        return text.Append('\n').ToString();
    }

    public static (Meeting? Meeting, List<MinuteLine> Lines) Read(string markdown)
    {
        var rows = Joined(markdown.Replace("\r", "", StringComparison.Ordinal).Split('\n')).Where(r => r.Trim().Length > 0).ToList();
        Meeting? meeting = null;
        if (rows.Count >= 2 && rows[0].StartsWith("# ", StringComparison.Ordinal) && Header().Match(rows[1].Trim()) is { Success: true } header)
        {
            meeting = Parse(Inline(rows[0][2..]).Aggregate("", (all, p) => all + p.Text), header);
            if (meeting is not null)
                rows.RemoveRange(0, 2);
        }

        return (meeting, [.. rows.Select(Row)]);
    }

    /// <summary>A new minutes file named by date and meeting, such as "2026-12-26 Design review.md", or " (2)" when taken.</summary>
    public static string NewFile(string folder, Meeting meeting)
    {
        var name = string.Concat(meeting.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.');
        var start = $"{meeting.Date:yyyy-MM-dd} {(name.Length == 0 ? "Meeting" : name)}";
        var path = Path.Combine(folder, start + ".md");
        for (var n = 2; File.Exists(path) || Directory.Exists(FilesFolder(path)); n++)
            path = Path.Combine(folder, $"{start} ({n}).md");
        return path;
    }

    /// <summary>Where a minutes file keeps its images.</summary>
    public static string FilesFolder(string minutesFile) => Path.ChangeExtension(minutesFile, null) + " files";

    private static string Line(MinuteLine line) => line switch
    {
        { Image: { } image } => $"![]({image.Replace(" ", "%20", StringComparison.Ordinal).Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal)})",
        { Heading: > 0 } => new string('#', line.Heading) + " " + Inline(line.Parts, atStart: false),
        { Bullet: > 0 } => new string(' ', 2 * (line.Bullet - 1)) + "- " + Inline(line.Parts, atStart: false),
        _ => Inline(line.Parts, atStart: true),
    };

    private static string Inline(IReadOnlyList<TextPart> parts, bool atStart)
    {
        // Only the styles that change are marked between parts. Closing and opening the same one would put four stars together,
        // which reads back as bold twice.
        var text = new StringBuilder();
        var now = new TextPart("");
        foreach (var part in parts.Where(p => p.Text.Length > 0))
        {
            text.Append(Change(now, part with { Text = "" }));
            text.Append(Escape(part.Text, atStart && text.Length == 0));
            now = part with { Text = "" };
        }

        return text.Append(Change(now, new TextPart(""))).ToString();
    }

    private static string Change(TextPart from, TextPart to) =>
        (from.Italic && !to.Italic ? "*" : "") + (from.Bold && !to.Bold ? "**" : "") + (from.Strike && !to.Strike ? "~~" : "") + (from.Underline && !to.Underline ? "</u>" : "") +
        (!from.Underline && to.Underline ? "<u>" : "") + (!from.Strike && to.Strike ? "~~" : "") + (!from.Bold && to.Bold ? "**" : "") + (!from.Italic && to.Italic ? "*" : "");

    private static string Escape(string text, bool atStart)
    {
        var escaped = new StringBuilder();
        foreach (var c in text)
        {
            if (c == '\n')
                escaped.Append("\\\n");
            else
                escaped.Append(@"\*_~<[]!".Contains(c, StringComparison.Ordinal) ? "\\" + c : c);
        }

        // Only what would start a heading or a bullet needs it at the start.
        return atStart && (escaped.Length > 0 && escaped[0] == '#' || escaped.ToString().StartsWith("- ", StringComparison.Ordinal)) ? "\\" + escaped : escaped.ToString();
    }

    /// <summary>A line that ends in a backslash goes on in the next, as a line break inside the paragraph.</summary>
    private static IEnumerable<string> Joined(string[] rows)
    {
        var current = new StringBuilder();
        foreach (var row in rows)
        {
            var slashes = row.Length - row.TrimEnd('\\').Length;
            if (slashes % 2 == 1)
            {
                current.Append(row, 0, row.Length - 1).Append('\n');
                continue;
            }

            yield return current.Append(row).ToString();
            current.Clear();
        }

        if (current.Length > 0)
            yield return current.ToString();
    }

    private static MinuteLine Row(string row)
    {
        if (Image().Match(row.Trim()) is { Success: true } image)
            return new([], Image: Uri.UnescapeDataString(image.Groups[1].Value));
        if (HeadingRow().Match(row) is { Success: true } heading)
            return new(Inline(heading.Groups[2].Value), Heading: heading.Groups[1].Length);
        if (BulletRow().Match(row) is { Success: true } bullet)
            return new(Inline(bullet.Groups[2].Value), Bullet: bullet.Groups[1].Length / 2 + 1);
        return new(Inline(row));
    }

    private static List<TextPart> Inline(string text)
    {
        List<TextPart> parts = [];
        var style = new TextPart("");
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
                Add(text[++i]);
            else if (At("<u>"))
                (style, i) = (style with { Underline = true }, i + 2);
            else if (At("</u>"))
                (style, i) = (style with { Underline = false }, i + 3);
            else if (At("~~"))
                (style, i) = (style with { Strike = !style.Strike }, i + 1);
            else if (At("**"))
                (style, i) = (style with { Bold = !style.Bold }, i + 1);
            else if (text[i] == '*')
                style = style with { Italic = !style.Italic };
            else
                Add(text[i]);

            bool At(string marker) => string.CompareOrdinal(text, i, marker, 0, marker.Length) == 0;
        }

        return parts;

        void Add(char c)
        {
            if (parts.Count > 0 && parts[^1] with { Text = "" } == style)
                parts[^1] = parts[^1] with { Text = parts[^1].Text + c };
            else
                parts.Add(style with { Text = c.ToString() });
        }
    }

    private static Meeting? Parse(string name, Match header)
    {
        if (!DateOnly.TryParseExact(header.Groups[1].Value, "d MMMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return null;
        if (header.Groups[2].Success)
            return TimeOnly.TryParseExact(header.Groups[2].Value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) && TimeOnly.TryParseExact(header.Groups[3].Value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
                ? new(name, date, from, to)
                : null;
        return new(name, date, null, null);
    }

    [GeneratedRegex(@"^\*(\d{1,2} \w+ \d{4}), (?:(\d\d:\d\d) to (\d\d:\d\d)|full day)\*$")]
    private static partial Regex Header();

    [GeneratedRegex(@"^!\[\]\((.*)\)$")]
    private static partial Regex Image();

    [GeneratedRegex(@"^(#{2,6}) (.*)$")]
    private static partial Regex HeadingRow();

    [GeneratedRegex(@"^( *)- (.*)$")]
    private static partial Regex BulletRow();
}

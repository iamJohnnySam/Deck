namespace Deck.Core.Live;

/// <summary>The texts copied last, newest first. They are only ever in memory.</summary>
public sealed class CopiedTexts
{
    /// <summary>Longer texts are left out, so a huge copy cannot fill the memory.</summary>
    public const int MaxLength = 100_000;

    private readonly List<string> items = [];

    public IReadOnlyList<string> Items => items;

    /// <summary>Returns whether the list changed. A text that is already there moves to the top.</summary>
    public bool Add(string? text, int most)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength || (items.Count > 0 && items[0] == text))
            return false;
        items.Remove(text);
        items.Insert(0, text);
        Trim(most);
        return true;
    }

    public void Trim(int most)
    {
        if (items.Count > most)
            items.RemoveRange(most, items.Count - most);
    }

    public void Remove(string text) => items.Remove(text);
    public void Clear() => items.Clear();

    /// <summary>The start of a text on one line.</summary>
    public static string Preview(string text)
    {
        var line = string.Join(' ', text[..Math.Min(text.Length, 400)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length > 120 ? line[..120] + "…" : line;
    }
}

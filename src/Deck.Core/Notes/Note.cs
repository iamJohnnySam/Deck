using System.Text.Json;
using System.Text.Json.Serialization;

namespace Deck.Core.Notes;

public enum NoteKind { Note, Checklist, Reminder, GitHub }

public enum Repeat { Never, Daily, Weekdays, Weekly, Monthly, Yearly }

/// <summary>Text with one look.</summary>
public sealed record TextPart(string Text, bool Bold = false, bool Italic = false, bool Underline = false, bool Strike = false);

/// <summary>One paragraph. Bullet is 0 for none, or how deep the bullet is.</summary>
public sealed record TextLine(List<TextPart> Parts, int Bullet = 0);

/// <summary>An issue that has not been sent yet.</summary>
public sealed record IssueDraft
{
    public string Title { get; init => field = value ?? ""; } = "";
    public string Body { get; init => field = value ?? ""; } = "";
    public List<string> Labels { get; init => field = value ?? []; } = [];

    /// <summary>Set before it is sent, and cleared once it is known whether that worked. So if it is there, the issue may exist already.</summary>
    public DateTimeOffset? SentAt { get; init; }

    public bool SameText(IssueDraft? other) => other is not null && Title == other.Title && Body == other.Body && Labels.SequenceEqual(other.Labels);
}

public sealed record CheckItem(string Text, bool IsDone = false);

/// <summary>One sticky note, as saved in its own file. The file's name is its id.</summary>
public sealed record Note
{
    [JsonIgnore]
    public string Id { get; init; } = "";
    public NoteKind Kind { get; init; }
    public string Title { get; init => field = value ?? ""; } = "";
    public string Colour { get; init => field = value ?? ""; } = "";
    public List<TextLine> Text { get; init => field = value ?? []; } = [];
    public List<CheckItem> Items { get; init => field = value ?? []; } = [];
    public bool HideDone { get; init; }

    /// <summary>The date and time the user chose, on the clock of whichever PC shows it. Repeats are counted from it.</summary>
    public DateTime? Start { get; init; }

    /// <summary>The time that comes next, or that is waiting to be dealt with.</summary>
    public DateTime? Due { get; init; }
    public Repeat Repeat { get; init; }
    public DateTimeOffset? SnoozedUntil { get; init; }
    public bool IsDone { get; init; }

    /// <summary>For a GitHub note, such as "owner/name". Its issues are not part of the note.</summary>
    public string Repository { get; init => field = value ?? ""; } = "";
    public IssueDraft? Draft { get; init; }

    public DateTimeOffset Created { get; init; }
    public DateTimeOffset Changed { get; init; }

    /// <summary>Set while the note is in the bin.</summary>
    public DateTimeOffset? DeletedAt { get; init; }

    /// <summary>Keeps what a newer version of Deck wrote.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }

    [JsonIgnore]
    public string PlainText => string.Join('\n', Text.Select(l => string.Concat(l.Parts.Select(p => p.Text))).Concat(Items.Select(i => i.Text)).Concat(Draft is null ? [] : [Draft.Title, Draft.Body]));

    /// <summary>The title, or else the first words.</summary>
    [JsonIgnore]
    public string Name => FirstLine(Title) ?? FirstLine(Repository) ?? FirstLine(PlainText) ?? Kind switch
    {
        NoteKind.GitHub => "GitHub issues",
        NoteKind.Checklist => "Empty checklist",
        NoteKind.Reminder => "Empty reminder",
        _ => "Empty note",
    };

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(Repository) && string.IsNullOrWhiteSpace(PlainText);

    private static string? FirstLine(string text) =>
        text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) is { } line ? line.Length > 80 ? line[..80] : line : null;
}

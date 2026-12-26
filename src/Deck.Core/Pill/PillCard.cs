namespace Deck.Core.Pill;

/// <summary>How much a card asks for. Later ones come first.</summary>
public enum PillUrgency
{
    /// <summary>Good to know. It may tuck away.</summary>
    Quiet,

    /// <summary>Goes on, and stays in sight until it ends.</summary>
    Steady,

    /// <summary>Shown for a moment, in front of the others.</summary>
    Brief,

    /// <summary>Opens the pill by itself until it is answered.</summary>
    Insisting,
}

/// <summary>A button on a card. One with a glyph is round, and its label is its tip.</summary>
public sealed record PillButton(string Id, string Label, string? Glyph = null);

/// <summary>One thing the pill can tell. Cards that say the same are equal, so their buttons must be shared lists.</summary>
public sealed record PillCard(string Id, string Glyph, string Title, PillUrgency Urgency)
{
    public string? Detail { get; init; }

    /// <summary>From 0 to 1, or null for no bar.</summary>
    public double? Level { get; init; }

    /// <summary>A picture to show in place of the glyph.</summary>
    public object? Picture { get; init; }

    public IReadOnlyList<PillButton> Buttons { get; init; } = [];

    /// <summary>Must stay in sight even over a full-screen window.</summary>
    public bool ShowsOverFullScreen { get; init; }
}

using Deck.Core.Edge;

namespace Deck.App.Notes;

/// <summary>Where a note is on this PC, in physical pixels.</summary>
public sealed record NotePlace(int X, int Y, int Width, int Height, bool IsOpen = false, bool OnTop = false)
{
    public PixelRect Rect() => new(X, Y, Width, Height);
}

/// <summary>Kept on this PC only, because screens differ and moving a note is not a change to it.</summary>
public sealed record NotesLayout
{
    public Dictionary<string, NotePlace> Notes { get; init => field = value ?? []; } = [];
}

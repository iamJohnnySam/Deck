namespace Deck.Core.Pins;

public enum PinKind { Program, File, Folder, Link }

public sealed record PinnedItem(string Id, string Name, PinKind Kind, string Target, string? Arguments = null, string? Icon = null);

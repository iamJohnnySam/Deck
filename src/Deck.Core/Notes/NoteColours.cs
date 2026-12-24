using Deck.Core.Settings;

namespace Deck.Core.Notes;

public sealed record NoteColour(string Name, Rgb Paper, Rgb Bar, Rgb DarkPaper, Rgb DarkBar);

/// <summary>The paper colours, each with a darker form for the dark theme.</summary>
public static class NoteColours
{
    public static IReadOnlyList<NoteColour> All { get; } =
    [
        new("Yellow", new(255, 244, 184), new(250, 226, 130), new(66, 58, 28), new(84, 73, 32)),
        new("Orange", new(255, 226, 200), new(252, 203, 160), new(70, 47, 30), new(88, 58, 35)),
        new("Pink", new(253, 220, 232), new(247, 192, 213), new(68, 40, 52), new(86, 49, 64)),
        new("Purple", new(233, 224, 250), new(213, 198, 244), new(52, 43, 72), new(65, 53, 90)),
        new("Blue", new(214, 232, 250), new(184, 213, 244), new(32, 50, 70), new(38, 62, 88)),
        new("Green", new(218, 241, 214), new(188, 227, 182), new(34, 56, 38), new(41, 70, 46)),
        new("Grey", new(238, 238, 236), new(218, 218, 215), new(46, 47, 50), new(59, 60, 64)),
    ];

    public static NoteColour Find(string name) => All.FirstOrDefault(c => c.Name == name) ?? All[0];

    public static Rgb Ink(bool dark) => dark ? new(243, 243, 240) : new(32, 32, 30);
}

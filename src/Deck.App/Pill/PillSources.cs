using Deck.App.Notes;
using Deck.App.Tools;
using Deck.Core.Apps;
using Deck.Core.Pill;

namespace Deck.App.Pill;

/// <summary>Reminders that are due.</summary>
public sealed class ReminderCards(NotesApp notes) : IPillSource
{
    private double snoozeMinutes;
    private IReadOnlyList<PillButton> buttons = [];

    public IEnumerable<PillCard> Cards(TimeSpan now)
    {
        var minutes = notes.SnoozeTime.TotalMinutes;
        if (buttons.Count == 0 || minutes != snoozeMinutes)
            (snoozeMinutes, buttons) = (minutes, [new("done", "Done"), new("snooze", minutes == 1 ? "In 1 minute" : $"In {minutes:0} minutes"), new("tomorrow", "Tomorrow"), new("open", "Open")]);
        return notes.Due.Select(n => new PillCard(n.Id, "\uEA8F", n.Name, PillUrgency.Insisting) { Detail = n.Due?.ToString("g"), Buttons = buttons });
    }

    public void Press(string card, string button)
    {
        switch (button)
        {
            case "done": notes.Done(card); break;
            case "snooze": notes.Snooze(card); break;
            case "tomorrow": notes.SnoozeUntilTomorrow(card); break;
            case "open": notes.Open(card, true); break;
        }
    }
}

/// <summary>Tools that send mouse input by themselves, which must always be in sight. Tools come from modules, so they are read from the catalog.</summary>
public sealed class ToolCards(AppCatalog catalog) : IPillSource
{
    private IEnumerable<Tool> Tools => catalog.All.OfType<Tool>();

    private static readonly IReadOnlyList<PillButton> Buttons = [new("stop", "Stop", "\uE71A")];

    public IEnumerable<PillCard> Cards(TimeSpan now) => Tools.Where(t => t.IsRunning && t.ShowsMark)
        .Select(t => new PillCard(t.Descriptor.Id, t.Descriptor.Icon, t.Descriptor.Name, PillUrgency.Steady)
        {
            Detail = $"{t.StopShortcut} stops it", Buttons = Buttons, ShowsOverFullScreen = true,
        });

    public void Press(string card, string button) => Tools.FirstOrDefault(t => t.Descriptor.Id == card)?.Stop();
}

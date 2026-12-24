using Deck.Core.Apps;

namespace Deck.App.Tools;

/// <summary>Follows which tools are running, for the tray icon and the mark on screen, and stops one that is turned off.</summary>
public sealed class RunningTools
{
    private readonly IReadOnlyList<Tool> tools;
    private readonly AppCatalog catalog;

    public RunningTools(IReadOnlyList<Tool> tools, AppCatalog catalog)
    {
        (this.tools, this.catalog) = (tools, catalog);
        foreach (var tool in tools)
        {
            tool.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(Tool.IsRunning) || (tool.IsRunning && change.PropertyName is (nameof(Tool.ShowsMark) or nameof(Tool.StopShortcut))))
                    Changed?.Invoke();
            };
        }

        catalog.Changed += () =>
        {
            foreach (var tool in tools.Where(t => !IsOn(t)))
                tool.Stop();
        };
    }

    public event Action? Changed;

    /// <summary>What is running, or null.</summary>
    public string? Summary => Describe(tools.Where(t => t.IsRunning));

    /// <summary>What the mark on screen says, or null when there is none.</summary>
    public string? Mark => Describe(tools.Where(t => t.IsRunning && t.ShowsMark));

    /// <summary>Returns a message for the user when a tool that should start with Deck could not.</summary>
    public string? StartWithDeck() =>
        tools.OfType<MouseMover>().FirstOrDefault(m => m.StartsWithDeck && IsOn(m))?.Start();

    public void Locked()
    {
        foreach (var tool in tools)
            tool.Locked();
    }

    public void Unlocked()
    {
        foreach (var tool in tools.Where(IsOn))
            tool.Unlocked();
    }

    private bool IsOn(Tool tool) => catalog.IsOn(tool.Descriptor.Id);

    private static string? Describe(IEnumerable<Tool> running) => running.Select(t => t.Descriptor.Name).ToList() switch
    {
        [] => null,
        [var one] => $"{one} is running",
        [var first, .. var others] => $"{first} and {string.Join(" and ", others.Select(o => char.ToLowerInvariant(o[0]) + o[1..]))} are running",
    };
}

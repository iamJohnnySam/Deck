using Deck.Core.Apps;

namespace Deck.App.Tools;

/// <summary>Follows which tools are running, for the tray icon and the mark on screen, and stops one that is turned off.</summary>
public sealed class RunningTools
{
    private readonly AppCatalog catalog;
    private readonly HashSet<Tool> followed = [];

    /// <summary>Follows the tools in the catalog, which come and go as modules are added and removed.</summary>
    public RunningTools(AppCatalog catalog)
    {
        this.catalog = catalog;
        Follow();
        catalog.Changed += () =>
        {
            // One that left the catalog is stopped too, so a removed module cannot go on clicking.
            foreach (var tool in followed.Where(t => !Tools.Contains(t) || !IsOn(t)))
                tool.Stop();
            Follow();
        };
    }

    private IReadOnlyList<Tool> Tools => [.. catalog.All.OfType<Tool>()];

    private void Follow()
    {
        foreach (var tool in Tools.Where(followed.Add))
        {
            tool.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(Tool.IsRunning) || (tool.IsRunning && change.PropertyName is (nameof(Tool.ShowsMark) or nameof(Tool.StopShortcut))))
                    Changed?.Invoke();
            };
        }
    }

    public event Action? Changed;

    /// <summary>What is running, or null.</summary>
    public string? Summary => Describe(Tools.Where(t => t.IsRunning));

    /// <summary>What the mark on screen says, or null when there is none.</summary>
    public string? Mark => Describe(Tools.Where(t => t.IsRunning && t.ShowsMark));

    /// <summary>Returns a message for the user when a tool that should start with Deck could not.</summary>
    public string? StartWithDeck() =>
        Tools.FirstOrDefault(t => t.StartsWithDeck && IsOn(t))?.Start();

    public void Locked()
    {
        foreach (var tool in Tools)
            tool.Locked();
    }

    public void Unlocked()
    {
        foreach (var tool in Tools.Where(IsOn))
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

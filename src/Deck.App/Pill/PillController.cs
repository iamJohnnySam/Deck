using Deck.App.Platform;
using Deck.Core.Edge;
using Deck.Core.Pill;
using Deck.Core.Settings;

namespace Deck.App.Pill;

public interface IPillSurface
{
    /// <summary>Whether a point is on the pill, or between it and its edge.</summary>
    bool Contains(PixelPoint point);
    void Show(PillView view, MonitorInfo monitor, bool isAtBottom);
    event Action<string, string>? Pressed;
}

/// <summary>Collects the cards, and tells the pill what to show.</summary>
public sealed class PillController
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromMilliseconds(250);

    private readonly IReadOnlyList<IPillSource> sources;
    private readonly IPillSurface surface;
    private readonly IMonitorService monitors;
    private readonly IPointerService pointer;
    private readonly IFullScreenDetector fullScreen;
    private readonly LiveSettings<AppearanceSettings> appearance;
    private readonly LiveSettings<MachineSettings> machine;
    private readonly PillBoard board = new();
    private Dictionary<string, IPillSource> owners = [];
    private IReadOnlyList<PillCard> cards = [];
    private TimeSpan? readAt;
    private bool isFullScreen;
    private (PillView View, MonitorInfo Monitor, bool IsAtBottom)? shown;

    public PillController(IReadOnlyList<IPillSource> sources, IPillSurface surface, IMonitorService monitors, IPointerService pointer,
        IFullScreenDetector fullScreen, LiveSettings<AppearanceSettings> appearance, LiveSettings<MachineSettings> machine)
    {
        (this.sources, this.surface, this.monitors, this.pointer, this.fullScreen) = (sources, surface, monitors, pointer, fullScreen);
        (this.appearance, this.machine) = (appearance, machine);
        surface.Pressed += (card, button) =>
        {
            if (owners.TryGetValue(card, out var owner))
                owner.Press(card, button);
            Refresh();
        };
    }

    /// <summary>Reads the cards again at the next tick, for news that should not wait.</summary>
    public void Refresh() => readAt = null;

    /// <summary>Called every few milliseconds with a steadily increasing time.</summary>
    public void Tick(TimeSpan now)
    {
        if (monitors.Current.FirstOrDefault(m => m.IsPrimary) is not { } main)
            return;
        if (readAt is null || now - readAt >= ReadEvery)
        {
            readAt = now;
            Read(now);
            isFullScreen = cards.Count > 0 && fullScreen.IsFullScreen(main);
        }

        var isOver = cards.Count > 0 && surface.Contains(pointer.Position);
        var view = board.Update(cards, isOver, isFullScreen, appearance.Current.PillTucks, now);
        var isAtBottom = appearance.Current.PillAtBottom;
        if (machine.Current.Side == (isAtBottom ? Side.Bottom : Side.Top))
            isAtBottom = !isAtBottom;
        if (shown is { } last && last.View.Shape == view.Shape && last.View.Cards.SequenceEqual(view.Cards) && last.Monitor == main && last.IsAtBottom == isAtBottom)
            return;
        shown = (view, main, isAtBottom);
        surface.Show(view, main, isAtBottom);
    }

    private void Read(TimeSpan now)
    {
        List<PillCard> next = [];
        var nextOwners = new Dictionary<string, IPillSource>();
        foreach (var source in appearance.Current.Pill ? sources : [])
        {
            foreach (var card in source.Cards(now))
            {
                next.Add(card);
                nextOwners[card.Id] = source;
            }
        }

        (cards, owners) = (next, nextOwners);
    }
}

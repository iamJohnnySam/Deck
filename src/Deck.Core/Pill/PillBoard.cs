namespace Deck.Core.Pill;

public enum PillShape { Away, Tucked, Small, Open }

/// <summary>What the pill looks like now. The first card is the one a small pill shows.</summary>
public sealed record PillView(PillShape Shape, IReadOnlyList<PillCard> Cards)
{
    public static PillView Nothing { get; } = new(PillShape.Away, []);
}

/// <summary>Decides which cards the pill shows, and how large.</summary>
public sealed class PillBoard
{
    private static readonly TimeSpan QuietFor = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan OpensAfter = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan ClosesAfter = TimeSpan.FromMilliseconds(400);

    private readonly Dictionary<string, (string Title, TimeSpan At)> news = [];
    private TimeSpan? overSince;
    private TimeSpan? leftAt;
    private bool isHeldOpen;

    public PillView Update(IReadOnlyList<PillCard> cards, bool isPointerOver, bool isFullScreen, bool tucksQuiet, TimeSpan now)
    {
        PillCard[] shown = [.. cards.Where(c => !isFullScreen || c.ShowsOverFullScreen).OrderByDescending(c => c.Urgency switch
        {
            // A change of volume is only in front for a moment, but answers something the user is doing.
            PillUrgency.Brief => 2,
            PillUrgency.Insisting => 3,
            PillUrgency.Steady => 1,
            _ => 0,
        })];
        Note(shown, now);
        Follow(isPointerOver && shown.Length > 0, now);
        if (shown.Length == 0)
            return PillView.Nothing;

        PillCard[] lasting = [.. shown.Where(c => c.Urgency != PillUrgency.Brief)];
        if (isHeldOpen && lasting.Length > 0)
            return new(PillShape.Open, lasting);
        if (shown.Where(c => c.Urgency == PillUrgency.Insisting).ToArray() is { Length: > 0 } insisting)
            return new(PillShape.Open, insisting);
        var isTucked = tucksQuiet && shown.All(c => c.Urgency == PillUrgency.Quiet && now - news[c.Id].At >= QuietFor);
        return new(isTucked ? PillShape.Tucked : PillShape.Small, shown);
    }

    private void Note(PillCard[] shown, TimeSpan now)
    {
        foreach (var gone in news.Keys.Except(shown.Select(c => c.Id)).ToList())
            news.Remove(gone);
        foreach (var card in shown)
            if (!news.TryGetValue(card.Id, out var known) || known.Title != card.Title)
                news[card.Id] = (card.Title, now);
    }

    /// <summary>Opens for a pointer that rests, and stays open for one that slips off for a moment.</summary>
    private void Follow(bool isOver, TimeSpan now)
    {
        if (isOver)
        {
            leftAt = null;
            overSince ??= now;
            isHeldOpen |= now - overSince >= OpensAfter;
            return;
        }

        overSince = null;
        leftAt ??= now;
        isHeldOpen &= now - leftAt < ClosesAfter;
    }
}

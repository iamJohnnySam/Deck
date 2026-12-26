using Deck.Core.Pill;

namespace Deck.App.Pill;

/// <summary>Something that has cards for the pill.</summary>
public interface IPillSource
{
    /// <summary>What there is to tell now. Asked for several times a second, so it must be quick.</summary>
    IEnumerable<PillCard> Cards(TimeSpan now);

    /// <summary>A button on one of its cards was pressed.</summary>
    void Press(string card, string button);
}

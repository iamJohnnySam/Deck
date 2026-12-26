using CommunityToolkit.Mvvm.ComponentModel;
using Deck.Core.Pill;

namespace Deck.App.Pill;

/// <summary>A card on the screen. It stays the same item while its card changes, so a button is not replaced under the pointer.</summary>
public sealed partial class PillItem(PillCard card) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPicture), nameof(HasGlyph), nameof(HasDetail), nameof(HasLevel), nameof(Level))]
    public partial PillCard Card { get; set; } = card;

    [ObservableProperty]
    public partial IReadOnlyList<PillButton> Round { get; private set; } = [.. card.Buttons.Where(b => b.Glyph is not null)];

    [ObservableProperty]
    public partial IReadOnlyList<PillButton> Wide { get; private set; } = [.. card.Buttons.Where(b => b.Glyph is null)];

    public bool HasPicture => Card.Picture is not null;
    public bool HasGlyph => !HasPicture;
    public bool HasDetail => !string.IsNullOrEmpty(Card.Detail);
    public bool HasLevel => Card.Level is not null;
    public double Level => Math.Clamp(Card.Level ?? 0, 0, 1);

    partial void OnCardChanged(PillCard oldValue, PillCard newValue)
    {
        if (!ReferenceEquals(oldValue.Buttons, newValue.Buttons))
            (Round, Wide) = ([.. newValue.Buttons.Where(b => b.Glyph is not null)], [.. newValue.Buttons.Where(b => b.Glyph is null)]);
    }
}

using System.ComponentModel;

namespace Deck.Core.Apps;

/// <summary>An app that shows a short value on the bar in place of its icon.</summary>
public interface ILiveApp : INotifyPropertyChanged
{
    /// <summary>A few characters, or null to show the icon.</summary>
    string? Reading { get; }

    /// <summary>A small character above the value that says what it is, when the value does not say it by itself.</summary>
    string? Sign { get; }

    /// <summary>The value in words, for the tip and for screen readers.</summary>
    string? InWords { get; }
}

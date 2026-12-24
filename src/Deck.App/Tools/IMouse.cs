using Deck.Core.Edge;
using Deck.Core.Tools;

namespace Deck.App.Tools;

/// <summary>What lies under a point on screen.</summary>
public enum ClickTarget { Normal, Deck, Protected }

/// <summary>The real mouse. Each method that sends input returns false when Windows did not accept it.</summary>
public interface IMouse
{
    /// <summary>In physical pixels.</summary>
    PixelPoint Position { get; }
    bool AnyButtonDown { get; }
    bool AnyKeyDown { get; }

    /// <summary>How long since any mouse or keyboard input, Deck's own included.</summary>
    TimeSpan IdleFor { get; }
    bool OnBattery { get; }

    ClickTarget TargetAt(PixelPoint point);

    /// <summary>Presses and releases together, so a button can never be left held down.</summary>
    bool Click(MouseButton button, bool twice, PixelPoint? at);
    bool MoveTo(PixelPoint point);

    /// <summary>Counts as input to Windows without moving the pointer.</summary>
    bool Nudge();

    /// <summary>One step down and one back up.</summary>
    bool Scroll();
}

/// <summary>Calls back on the thread that started it. After <see cref="Stop"/> returns, no more calls come.</summary>
public interface ITicker
{
    void Start(TimeSpan period, Action tick);
    void Stop();
}

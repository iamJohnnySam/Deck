using Microsoft.Win32;

namespace Deck.App.Platform;

/// <summary>Tells when the user can no longer see the screen: Windows is locked, asleep, or shown to someone else.</summary>
public sealed class SessionWatch : IDisposable
{
    private readonly Action left;
    private readonly Action returned;
    private bool isLocked;

    public SessionWatch(Action left, Action returned)
    {
        (this.left, this.returned) = (left, returned);
        SystemEvents.SessionSwitch += OnSession;
        SystemEvents.PowerModeChanged += OnPower;
    }

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= OnSession;
        SystemEvents.PowerModeChanged -= OnPower;
    }

    private void OnSession(object sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
                isLocked = true;
                left();
                break;
            case SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff:
                left();
                break;
            case SessionSwitchReason.SessionUnlock:
                isLocked = false;
                returned();
                break;
        }
    }

    private void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
            left();
        else if (e.Mode == PowerModes.Resume && !isLocked)
            returned();
    }
}

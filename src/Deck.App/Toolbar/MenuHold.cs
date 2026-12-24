namespace Deck.App.Toolbar;

/// <summary>Reports whether a menu is holding the toolbar open. WPF announces a closed menu late, sometimes after the next has opened.</summary>
public sealed class MenuHold(Action<bool> changed)
{
    private object? current;

    public void Opened(object menu)
    {
        current = menu;
        changed(true);
    }

    public void Closed(object menu, bool reopened)
    {
        if (menu != current || reopened)
            return;
        current = null;
        changed(false);
    }
}

using Deck.Core.Pins;

namespace Deck.Core.Apps;

public enum MenuCommand { Open, Action, Settings, Hide, TurnOff, Remove, OpenLocation, Unpin }

public sealed record MenuEntry(MenuCommand Command, string Label, string? ActionId = null, bool SeparatorBefore = false);

/// <summary>What the right-click menu holds for an app or a pinned item.</summary>
public static class AppMenu
{
    public static IReadOnlyList<MenuEntry> For(AppDescriptor app)
    {
        List<MenuEntry> menu = [new(MenuCommand.Open, "Open")];
        menu.AddRange(app.Actions.Select(a => new MenuEntry(MenuCommand.Action, a.Label, a.Id)));
        menu.Add(new(MenuCommand.Settings, "Settings...", SeparatorBefore: true));
        menu.Add(new(MenuCommand.Hide, "Hide from toolbar"));
        menu.Add(new(MenuCommand.TurnOff, "Turn off"));
        if (app.Kind != AppKind.BuiltIn)
            menu.Add(new(MenuCommand.Remove, "Remove..."));
        return menu;
    }

    public static IReadOnlyList<MenuEntry> For(PinnedItem pin)
    {
        List<MenuEntry> menu = [new(MenuCommand.Open, "Open")];
        if (pin.Kind != PinKind.Link)
            menu.Add(new(MenuCommand.OpenLocation, "Open file location"));
        menu.Add(new(MenuCommand.Settings, "Settings...", SeparatorBefore: true));
        menu.Add(new(MenuCommand.Unpin, "Unpin"));
        return menu;
    }
}

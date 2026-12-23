namespace Deck.Core.Settings;

/// <summary>Values match the Windows RegisterHotKey modifier flags.</summary>
[Flags]
public enum ShortcutModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

/// <summary>A keyboard shortcut. It needs Ctrl, Alt or Win so that it cannot capture ordinary typing.</summary>
public readonly record struct Shortcut(ShortcutModifiers Modifiers, string Key)
{
    private static readonly Dictionary<string, int> Keys = BuildKeys();

    public int VirtualKey => Keys[Key];

    public static IReadOnlyDictionary<string, int> KnownKeys => Keys;

    public static bool TryParse(string? text, out Shortcut shortcut)
    {
        shortcut = default;
        var modifiers = ShortcutModifiers.None;
        string? key = null;

        foreach (var part in (text ?? "").Split('+', StringSplitOptions.TrimEntries))
        {
            if (Enum.GetValues<ShortcutModifiers>().FirstOrDefault(m => m != 0 && m.ToString().Equals(part, StringComparison.OrdinalIgnoreCase)) is var modifier && modifier != 0)
                modifiers |= modifier;
            else if (key is null && Keys.Keys.FirstOrDefault(k => k.Equals(part, StringComparison.OrdinalIgnoreCase)) is { } known)
                key = known;
            else
                return false;
        }

        if (key is null || (modifiers & ~ShortcutModifiers.Shift) == 0)
            return false;

        shortcut = new(modifiers, key);
        return true;
    }

    public override string ToString()
    {
        var modifiers = Modifiers;
        ShortcutModifiers[] order = [ShortcutModifiers.Win, ShortcutModifiers.Ctrl, ShortcutModifiers.Alt, ShortcutModifiers.Shift];
        return string.Join('+', order.Where(m => modifiers.HasFlag(m)).Select(m => m.ToString()).Append(Key));
    }

    private static Dictionary<string, int> BuildKeys()
    {
        var keys = new Dictionary<string, int>
        {
            ["Space"] = 0x20, ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Escape"] = 0x1B,
            ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["End"] = 0x23, ["Home"] = 0x24,
            ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
            ["Insert"] = 0x2D, ["Delete"] = 0x2E,
        };
        for (var c = 'A'; c <= 'Z'; c++) keys[c.ToString()] = c;
        for (var c = '0'; c <= '9'; c++) keys[c.ToString()] = c;
        for (var i = 1; i <= 24; i++) keys[$"F{i}"] = 0x6F + i;
        return keys;
    }
}

using Microsoft.Win32;

namespace Deck.App.Platform;

/// <summary>Starts Deck when the user signs in, through their own Run key. No administrator rights are needed.</summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Deck";

    public static void Apply(bool startWithWindows)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (startWithWindows)
            key.SetValue(Name, CommandFor(Environment.ProcessPath!));
        else
            key.DeleteValue(Name, throwOnMissingValue: false);
    }

    /// <summary>For uninstalling. Leaves an entry that starts another copy of Deck.</summary>
    public static void RemoveOwn()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (IsOurs(key?.GetValue(Name) as string, Environment.ProcessPath!))
            key!.DeleteValue(Name, throwOnMissingValue: false);
    }

    /// <summary>An installed Deck is started through the launcher beside the updater, because an update replaces the folder that Deck runs from.</summary>
    internal static string CommandFor(string processPath) => $"\"{Launcher(processPath) ?? processPath}\"";

    internal static bool IsOurs(string? entry, string processPath)
    {
        var folder = InstallFolder(processPath) ?? Path.GetDirectoryName(processPath)!;
        return entry?.Trim('"').StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static string? Launcher(string processPath) =>
        InstallFolder(processPath) is { } folder && Path.Combine(folder, Path.GetFileName(processPath)) is var launcher && File.Exists(launcher) ? launcher : null;

    private static string? InstallFolder(string processPath) =>
        Path.GetDirectoryName(Path.GetDirectoryName(processPath)) is { } folder && File.Exists(Path.Combine(folder, "Update.exe")) ? folder : null;
}

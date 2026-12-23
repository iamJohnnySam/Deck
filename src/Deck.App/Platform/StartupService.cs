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
            key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else
            key.DeleteValue(Name, throwOnMissingValue: false);
    }
}

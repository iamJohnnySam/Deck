using System.ComponentModel;
using System.Diagnostics;
using Deck.Core.Pins;

namespace Deck.App.Platform;

public sealed class ItemLauncher : IItemLauncher
{
    private const int CancelledByUser = 1223;

    public string? Open(PinnedItem pin) => Start(pin.Name, new ProcessStartInfo(pin.Target)
    {
        UseShellExecute = true,
        Arguments = pin.Arguments ?? "",
        WorkingDirectory = pin.Kind == PinKind.Program ? Path.GetDirectoryName(pin.Target) : "",
    });

    public string? OpenLocation(PinnedItem pin) =>
        Start(pin.Name, new ProcessStartInfo("explorer.exe", $"/select,\"{pin.Target}\""));

    private static string? Start(string name, ProcessStartInfo info)
    {
        try
        {
            using var process = Process.Start(info);
            return null;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == CancelledByUser)
        {
            return null;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return $"{name} could not be opened: {e.Message}";
        }
    }
}

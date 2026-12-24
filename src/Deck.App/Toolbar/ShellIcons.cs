using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Deck.App.Platform;

namespace Deck.App.Toolbar;

/// <summary>Reads file icons one at a time: Windows sometimes returns none when several threads ask at once.</summary>
public static class ShellIcons
{
    private const uint IconFlag = 0x100;

    private static readonly BlockingCollection<(string Path, TaskCompletionSource<BitmapSource?> Result)> Requests = [];

    static ShellIcons()
    {
        // The Windows shell needs a single-threaded apartment to read icons.
        var thread = new Thread(Work) { IsBackground = true, Name = "File icons" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public static Task<BitmapSource?> ReadAsync(string path)
    {
        var result = new TaskCompletionSource<BitmapSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Requests.Add((path, result));
        return result.Task;
    }

    private static void Work()
    {
        foreach (var (path, result) in Requests.GetConsumingEnumerable())
        {
            try
            {
                result.SetResult(Read(path));
            }
            catch (Exception e) when (e is ExternalException or ArgumentException)
            {
                result.SetResult(null);
            }
        }
    }

    private static BitmapSource? Read(string path)
    {
        var info = new NativeMethods.ShellFileInfo();
        if (NativeMethods.SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf(info), IconFlag) == 0 || info.Icon == 0)
            return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally
        {
            NativeMethods.DestroyIcon(info.Icon);
        }
    }
}

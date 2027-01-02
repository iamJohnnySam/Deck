using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace Deck.Modules.VideoDownloader;

/// <summary>Where a download goes.</summary>
public static partial class FolderChoice
{
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>The user's Downloads folder, wherever they moved it to.</summary>
    public static string Downloads
    {
        get
        {
            var failed = SHGetKnownFolderPath(DownloadsId, 0, 0, out var text);
            try
            {
                return failed == 0 ? Marshal.PtrToStringUni(text)! : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
            finally
            {
                Marshal.FreeCoTaskMem(text);
            }
        }
    }

    /// <summary>Asks in Windows' own folder window. Null when the user closed it without choosing.</summary>
    public static string? Ask(VideoSource source, string start)
    {
        // Deck is behind the browser when Edge sends a video, and only a window that stays on top can bring the question forward.
        var front = new Window
        {
            Width = 1, Height = 1, WindowStyle = WindowStyle.None, AllowsTransparency = true, Opacity = 0, ShowInTaskbar = false, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Title = "Video downloader",
        };
        front.Show();
        front.Activate();
        try
        {
            var question = new OpenFolderDialog
            {
                Title = $"Save {(source.IsPrivate ? "the incognito download" : source.Title ?? $"the video from {new Uri(source.Link).Host}")} in",
                InitialDirectory = System.IO.Directory.Exists(start) ? start : Downloads, AddToRecent = false,
            };
            return question.ShowDialog(front) == true ? question.FolderName : null;
        }
        finally
        {
            front.Close();
        }
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, nint user, out nint path);
}

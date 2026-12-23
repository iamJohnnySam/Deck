using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Deck.App.Platform;

namespace Deck.App.Toolbar;

/// <summary>Shows the icon Windows uses for a file, loaded away from the UI thread.</summary>
public sealed class PinIcon : Image
{
    private const uint IconFlag = 0x100;

    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(string), typeof(PinIcon), new PropertyMetadata(null, (d, _) => ((PinIcon)d).Load()));

    public string? Target
    {
        get => (string?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    private void Load()
    {
        Source = null;
        if (Target is not { Length: > 0 } target)
            return;

        // The Windows shell needs a single-threaded apartment to read icons.
        var thread = new Thread(() =>
        {
            var icon = Read(target);
            Dispatcher.BeginInvoke(() =>
            {
                if (Target == target)
                    Source = icon;
            });
        }) { IsBackground = true, Name = "Pin icon" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static BitmapSource? Read(string target)
    {
        var info = new NativeMethods.ShellFileInfo();
        if (NativeMethods.SHGetFileInfoW(target, 0, ref info, (uint)Marshal.SizeOf(info), IconFlag) == 0 || info.Icon == 0)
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

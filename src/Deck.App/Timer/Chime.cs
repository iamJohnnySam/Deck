using System.ComponentModel;
using System.Media;

namespace Deck.App.Timer;

/// <summary>The sound at the end of a timer, one that Windows has.</summary>
public static class Chime
{
    public static void Ring()
    {
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
            if (File.Exists(file))
                new SoundPlayer(file).Play();
            else
                SystemSounds.Exclamation.Play();
        }
        catch (Exception problem) when (problem is InvalidOperationException or IOException or Win32Exception or TimeoutException)
        {
            // Without a sound, the pill still says that the time is up.
        }
    }
}

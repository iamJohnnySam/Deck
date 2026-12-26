using System.Runtime.InteropServices;
using System.Windows.Threading;
using Deck.App.Platform;
using Deck.Core.Pill;

namespace Deck.App.Pill;

public interface IVolume
{
    /// <summary>From 0 to 1, and whether the sound is off.</summary>
    event Action<double, bool>? Changed;
}

/// <summary>Shows the volume for a moment after it changes.</summary>
public sealed class VolumeCards : IPillSource
{
    private static readonly TimeSpan ShownFor = TimeSpan.FromSeconds(1.6);
    private readonly Func<bool> isOn;
    private (double Level, bool IsMuted)? news;
    private TimeSpan? until;

    public VolumeCards(IVolume volume, Func<bool> isOn)
    {
        this.isOn = isOn;
        volume.Changed += (level, isMuted) => (news, until) = ((level, isMuted), null);
    }

    public IEnumerable<PillCard> Cards(TimeSpan now)
    {
        if (news is not var (level, isMuted) || !isOn())
            return [];
        until ??= now + ShownFor;
        if (now >= until)
        {
            news = null;
            return [];
        }

        return [new("volume", isMuted ? "\uE74F" : "\uE767", isMuted ? "Muted" : $"{level * 100:0}%", PillUrgency.Brief) { Level = isMuted ? 0 : level }];
    }

    public void Press(string card, string button)
    {
    }
}

/// <summary>Hears from Windows when the volume of the usual speakers changes.</summary>
public sealed class WindowsVolume : IVolume, IDisposable
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Log log;
    private readonly Listener listener;
    private readonly IMMDeviceEnumerator? devices;
    private IAudioEndpointVolume? speakers;
    private (float Level, bool IsMuted)? last;

    public WindowsVolume(Log log)
    {
        this.log = log;
        listener = new(this);
        try
        {
            devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            Marshal.ThrowExceptionForHR(devices.RegisterEndpointNotificationCallback(listener));
        }
        catch (Exception problem) when (problem is COMException or InvalidCastException)
        {
            log.Error("Volume", problem);
        }

        Follow();
    }

    public event Action<double, bool>? Changed;

    public void Dispose()
    {
        _ = speakers?.UnregisterControlChangeNotify(listener);
        _ = devices?.UnregisterEndpointNotificationCallback(listener);
        speakers = null;
    }

    private void Follow()
    {
        if (devices is null)
            return;
        try
        {
            _ = speakers?.UnregisterControlChangeNotify(listener);
            (speakers, last) = (null, null);

            // A PC may have no speakers at all.
            if (devices.GetDefaultAudioEndpoint(0, 1, out var device) != 0)
                return;
            var kind = typeof(IAudioEndpointVolume).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(ref kind, 23, 0, out var found));
            speakers = (IAudioEndpointVolume)found;
            Marshal.ThrowExceptionForHR(speakers.GetMasterVolumeLevelScalar(out var level));
            Marshal.ThrowExceptionForHR(speakers.GetMute(out var isMuted));
            last = (level, isMuted);
            Marshal.ThrowExceptionForHR(speakers.RegisterControlChangeNotify(listener));
        }
        catch (Exception problem) when (problem is COMException or InvalidCastException)
        {
            log.Error("Volume", problem);
        }
    }

    private void Hear(float level, bool isMuted)
    {
        // Windows also calls when nothing changed, such as when a program starts to play.
        if (last == (level, isMuted))
            return;
        last = (level, isMuted);
        Changed?.Invoke(level, isMuted);
    }

    /// <summary>Windows calls this on threads of its own, which must not be kept waiting.</summary>
    [ComVisible(true)]
    private sealed class Listener(WindowsVolume owner) : IAudioEndpointVolumeCallback, IMMNotificationClient
    {
        public int OnNotify(nint data)
        {
            // A GUID, then whether it is muted, then the level.
            var (isMuted, level) = (Marshal.ReadInt32(data, 16) != 0, BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20)));
            owner.dispatcher.BeginInvoke(() => owner.Hear(level, isMuted));
            return 0;
        }

        public int OnDefaultDeviceChanged(int flow, int role, string? id)
        {
            if (flow == 0 && role == 1)
                owner.dispatcher.BeginInvoke(owner.Follow);
            return 0;
        }

        public int OnDeviceStateChanged(string id, uint state) => 0;
        public int OnDeviceAdded(string id) => 0;
        public int OnDeviceRemoved(string id) => 0;
        public int OnPropertyValueChanged(string id, PropertyKey key) => 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyKey { public Guid Format; public uint Id; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    // The methods up to the last one used, in the order Windows declares them.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint states, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid kind, uint context, nint options, [MarshalAs(UnmanagedType.IUnknown)] out object found);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool isMuted, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool isMuted);
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(nint data);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, uint state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
    }
}

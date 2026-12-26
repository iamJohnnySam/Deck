using System.Runtime.InteropServices;
using Deck.Core.Live;

namespace Deck.App.Live;

public sealed class SystemMeter : ISystemMeter
{
    public ProcessorTimes Processor() => GetSystemTimes(out var idle, out var kernel, out var user) ? new(idle, kernel, user) : default;

    public (ulong Used, ulong All) Memory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? (status.All - status.Free, status.All) : default;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong All, Free, AllPaged, FreePaged, AllVirtual, FreeVirtual, FreeExtended;
    }

    // A FILETIME is two halves of one 64-bit number, low half first.
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}

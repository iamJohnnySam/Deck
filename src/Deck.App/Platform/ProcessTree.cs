using System.Runtime.InteropServices;

namespace Deck.App.Platform;

/// <summary>Finds a program's window even when a script started the program that owns it.</summary>
public static class ProcessTree
{
    private const uint AllProcesses = 2;
    private const int Restore = 9;

    /// <summary>The process and everything it started that is still running, nearest first.</summary>
    public static IReadOnlyList<int> WithChildren(int processId)
    {
        var parents = Parents();
        List<int> found = [processId];
        for (var i = 0; i < found.Count; i++)
            found.AddRange(parents.Where(p => p.Parent == found[i] && !found.Contains(p.Id)).Select(p => p.Id).ToList());
        return found;
    }

    public static bool BringForward(int processId)
    {
        var family = WithChildren(processId).ToHashSet();
        nint window = 0;
        EnumWindows((candidate, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(candidate, out var owner);
            if (!family.Contains((int)owner) || !IsWindowVisible(candidate) || GetWindowTextLength(candidate) == 0)
                return true;
            window = candidate;
            return false;
        }, 0);
        if (window == 0)
            return false;
        if (IsIconic(window))
            ShowWindow(window, Restore);
        NativeMethods.SetForegroundWindow(window);
        return true;
    }

    private static List<(int Id, int Parent)> Parents()
    {
        List<(int, int)> all = [];
        var snapshot = CreateToolhelp32Snapshot(AllProcesses, 0);
        if (snapshot == -1)
            return all;
        try
        {
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
                all.Add(((int)entry.ProcessId, (int)entry.ParentProcessId));
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return all;
    }

    private delegate bool WindowCallback(nint window, nint data);

    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")] private static extern int GetWindowTextLength(nint window);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)] private static extern bool Process32First(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)] private static extern bool Process32Next(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public nint HeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
    }
}

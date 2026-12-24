using System.Runtime.InteropServices;
using Deck.App.Platform;
using Deck.Core.Edge;
using Deck.Core.Tools;
using Forms = System.Windows.Forms;

namespace Deck.App.Tools;

/// <summary>Sends mouse input through Windows.</summary>
public sealed class Mouse(IPointerService pointer) : IMouse
{
    private const uint Move = 0x0001, Absolute = 0x8000, AllScreens = 0x4000, Wheel = 0x0800;
    private const int Notch = 120;
    private const uint QueryLimited = 0x1000, TokenQuery = 0x0008, RootAncestor = 2;
    private const int IntegrityLevel = 25;
    private const int MaxIntegrity = int.MaxValue;
    private static readonly int OwnIntegrity = IntegrityOf(NativeMethods.GetCurrentProcess());

    public PixelPoint Position => pointer.Position;
    public bool AnyButtonDown => pointer.AnyButtonDown;
    // Everything after the mouse buttons is a key.
    public bool AnyKeyDown => Enumerable.Range(0x08, 0xFF - 0x08).Any(key => (NativeMethods.GetAsyncKeyState(key) & 0x8000) != 0);
    public bool OnBattery => Forms.SystemInformation.PowerStatus.PowerLineStatus == Forms.PowerLineStatus.Offline;

    public TimeSpan IdleFor
    {
        get
        {
            var last = new NativeMethods.LastInput { Size = Marshal.SizeOf<NativeMethods.LastInput>() };
            // Both counts wrap around together after 49 days.
            return NativeMethods.GetLastInputInfo(ref last) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - last.Time)) : TimeSpan.Zero;
        }
    }

    public ClickTarget TargetAt(PixelPoint point)
    {
        var window = NativeMethods.GetAncestor(NativeMethods.WindowFromPoint(new() { X = point.X, Y = point.Y }), RootAncestor);
        if (window == 0)
            return ClickTarget.Normal;
        _ = NativeMethods.GetWindowThreadProcessId(window, out var id);
        if (id == Environment.ProcessId)
            return ClickTarget.Deck;

        var process = NativeMethods.OpenProcess(QueryLimited, false, id);
        if (process == 0)
            return ClickTarget.Protected;
        try
        {
            return IntegrityOf(process) > OwnIntegrity ? ClickTarget.Protected : ClickTarget.Normal;
        }
        finally
        {
            NativeMethods.CloseHandle(process);
        }
    }

    public bool Click(MouseButton button, bool twice, PixelPoint? at)
    {
        // With the buttons swapped in Windows, the main click comes from the other one.
        if (NativeMethods.GetSystemMetrics(23) != 0)
            button = button switch { MouseButton.Left => MouseButton.Right, MouseButton.Right => MouseButton.Left, _ => button };
        var (down, up) = button switch { MouseButton.Left => (0x02u, 0x04u), MouseButton.Right => (0x08u, 0x10u), _ => (0x20u, 0x40u) };
        List<NativeMethods.Input> inputs = [];
        if (at is { } point)
            inputs.Add(To(point));
        for (var i = 0; i < (twice ? 2 : 1); i++)
            inputs.AddRange([Event(down), Event(up)]);
        return Send([.. inputs]);
    }

    public bool MoveTo(PixelPoint point) => Send(To(point));

    public bool Nudge() => Send(Event(Move));

    public bool Scroll() => Send(Event(Wheel, data: -Notch), Event(Wheel, data: Notch));

    private static bool Send(params NativeMethods.Input[] inputs) =>
        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.Input>()) == inputs.Length;

    private static NativeMethods.Input Event(uint flags, int x = 0, int y = 0, int data = 0) => new() { Mouse = new() { X = x, Y = y, Data = data, Flags = flags } };

    private static NativeMethods.Input To(PixelPoint point) => Event(Move | Absolute | AllScreens,
        ScreenCoordinate.ToAbsolute(point.X, NativeMethods.GetSystemMetrics(76), NativeMethods.GetSystemMetrics(78)),
        ScreenCoordinate.ToAbsolute(point.Y, NativeMethods.GetSystemMetrics(77), NativeMethods.GetSystemMetrics(79)));

    /// <summary>How trusted a process is. Windows drops input sent to a more trusted one.</summary>
    private static int IntegrityOf(nint process)
    {
        if (!NativeMethods.OpenProcessToken(process, TokenQuery, out var token))
            return MaxIntegrity;
        try
        {
            // A pointer and attributes, then the SID they point to: 8 bytes and one number, the level.
            var info = new byte[64];
            if (!NativeMethods.GetTokenInformation(token, IntegrityLevel, info, info.Length, out _))
                return MaxIntegrity;
            return BitConverter.ToInt32(info, 2 * nint.Size + 8);
        }
        finally
        {
            NativeMethods.CloseHandle(token);
        }
    }
}

using System.Windows.Threading;
using Deck.App.Platform;

namespace Deck.App.Tools;

/// <summary>
/// Calls back on the UI thread every few milliseconds, which the usual timers cannot do.
/// Only one call waits at a time, so a busy UI thread is never flooded.
/// </summary>
public sealed class PrecisionTicker : ITicker
{
    private const uint HighResolution = 0x2, AllAccess = 0x1F0003;
    private sealed class Run { public volatile bool Stopped; public volatile bool Waiting; }

    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private Run? current;

    public void Start(TimeSpan period, Action tick)
    {
        Stop();
        var run = current = new();
        new Thread(() => Loop(run, period, tick)) { IsBackground = true, Name = "Deck ticker" }.Start();
    }

    public void Stop()
    {
        if (current is not null)
            current.Stopped = true;
        current = null;
    }

    private void Loop(Run run, TimeSpan period, Action tick)
    {
        var timer = NativeMethods.CreateWaitableTimerExW(0, 0, HighResolution, AllAccess);
        try
        {
            while (!run.Stopped && !dispatcher.HasShutdownStarted)
            {
                if (timer == 0 || !NativeMethods.SetWaitableTimer(timer, -period.Ticks, 0, 0, 0, false))
                    Thread.Sleep(period);
                else
                    _ = NativeMethods.WaitForSingleObject(timer, uint.MaxValue);

                if (run.Stopped || run.Waiting)
                    continue;
                run.Waiting = true;
                dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
                {
                    run.Waiting = false;
                    if (!run.Stopped)
                        tick();
                });
            }
        }
        finally
        {
            if (timer != 0)
                NativeMethods.CloseHandle(timer);
        }
    }
}

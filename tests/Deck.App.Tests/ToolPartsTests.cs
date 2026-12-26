using Deck.App.Platform;
using Deck.App.Tools;

namespace Deck.App.Tests;

/// <summary>The parts Deck gives every tool.</summary>
public class ToolPartsTests
{
    [Fact]
    public void Input_matches_the_size_windows_expects() =>
        Assert.Equal(40, System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.Input>());

    [Fact]
    public void The_real_timer_keeps_pace_and_is_silent_after_a_stop()
    {
        int early = 0, late = 0;
        var thread = new Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var ticker = new PrecisionTicker();
            var stopped = false;
            ticker.Start(TimeSpan.FromMilliseconds(5), () => { if (stopped) late++; else early++; });
            // A call is already queued when this one stops the ticker.
            var queued = new PrecisionTicker();
            queued.Start(TimeSpan.FromMilliseconds(5), () => late++);
            Thread.Sleep(60);
            queued.Stop();
            var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            end.Tick += (_, _) =>
            {
                if (stopped)
                {
                    end.Stop();
                    dispatcher.InvokeShutdown();
                }

                stopped = true;
                ticker.Stop();
                end.Interval = TimeSpan.FromMilliseconds(100);
            };
            end.Start();
            System.Windows.Threading.Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        Assert.InRange(early, 25, 105);
        Assert.Equal(0, late);
    }
}

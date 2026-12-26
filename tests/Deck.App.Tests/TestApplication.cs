using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace Deck.App.Tests;

/// <summary>
/// The one WPF application a test process can have, on its own thread. Tests that use it share a collection, so they run one at a time.
/// </summary>
public static class TestApplication
{
    public const string Collection = "Application";

    private static readonly Lazy<Application> Shared = new(() =>
    {
        var ready = new TaskCompletionSource<Application>();
        var thread = new Thread(() =>
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            application.Dispatcher.BeginInvoke(() => ready.SetResult(application));
            application.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    });

    /// <summary>Runs a test on the application's thread.</summary>
    public static void Run(Action<Application> test) => Shared.Value.Dispatcher.Invoke(() => test(Shared.Value));

    /// <summary>Keeps windows working until something is so. Returns false when that took too long.</summary>
    public static bool WaitUntil(Func<bool> isDone, double seconds = 5)
    {
        var started = Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => frame.Continue = !isDone() && started.Elapsed.TotalSeconds < seconds;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        return isDone();
    }
}

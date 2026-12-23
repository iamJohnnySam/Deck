using System.Windows.Threading;
using Deck.App.Platform;
using Deck.Core.Settings;
using Deck.Core.Storage;

namespace Deck.App;

/// <summary>Runs the save folder sync shortly after each change and once a minute. Lives on the UI thread; the file work does not.</summary>
public sealed class SyncRunner
{
    private readonly SaveFolderSync sync;
    private readonly LiveSettings<MachineSettings> machine;
    private readonly Log log;
    private readonly DispatcherTimer soon = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer regular = new() { Interval = TimeSpan.FromMinutes(1) };
    private string? lastError;

    public SyncRunner(SaveFolderSync sync, LiveSettings<MachineSettings> machine, Log log)
    {
        (this.sync, this.machine, this.log) = (sync, machine, log);
        soon.Tick += (_, _) => Run();
        regular.Tick += (_, _) => Run();
        regular.Start();
    }

    public SyncReport? Last { get; private set; }

    public event Action<SyncReport>? Finished;

    public void RequestSoon()
    {
        soon.Stop();
        soon.Start();
    }

    public async Task RunAsync()
    {
        soon.Stop();
        SyncReport report;
        try
        {
            report = await sync.SyncAsync(machine.Current.SaveFolder);
        }
        catch (Exception e)
        {
            report = new(SyncState.Failed, [], [], e.Message);
        }

        if (report.Error is not null && report.Error != lastError)
            log.Error($"Sync: {report.Error}");
        lastError = report.Error;
        Last = report;
        Finished?.Invoke(report);
    }

    /// <summary>Sends the last changes before Deck exits, without holding Windows up.</summary>
    public void Finish()
    {
        soon.Stop();
        regular.Stop();
        var folder = machine.Current.SaveFolder;
        try
        {
            Task.Run(() => sync.SyncAsync(folder)).Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException e)
        {
            log.Error("Final sync", e);
        }
    }

    private void Run() => _ = RunAsync();
}

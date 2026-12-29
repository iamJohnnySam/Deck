using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using Deck.App.Platform;
using Deck.App.Tools;
using Deck.Core.Apps;
using Deck.Core.GitHub;

namespace Deck.Modules.RemoteAccess;

/// <summary>Reaches another PC that runs Deck, to browse the folders it shares and move files.</summary>
public sealed partial class RemoteAccess : ObservableObject, IDeckApp, IRunningApp
{
    public const string Missing = "Set the passphrase, GitHub token and repository in Remote access settings.";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly ToolServices services;
    private readonly Log log;
    private CancellationTokenSource? accepting;
    private RemoteWindow? window;

    public RemoteAccess(AppDescriptor descriptor, ToolServices services, Log log)
    {
        Descriptor = descriptor with { Icon = "\uE8AF" };
        (this.services, this.log) = (services, log);
        Settings = services.Settings(descriptor);
        Settings.Changed += key =>
        {
            if (key is not ("turn-url" or "turn-username" or "turn-password"))
                Restart();
        };
        Restart();
    }

    public AppDescriptor Descriptor { get; }
    public AppSettings Settings { get; }

    /// <summary>True while this PC accepts connections.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "Off";

    /// <summary>This PC's name as the other PC shows it.</summary>
    public string Name => Settings.Get<string>("name") is { Length: > 0 } chosen ? chosen.Trim() : Environment.MachineName;

    public object CreatePanel(AppSettings settings) => new RemotePanel(this);

    public void Invoke(string actionId)
    {
    }

    public void OpenWindow()
    {
        if (window is null)
        {
            window = new RemoteWindow(this);
            window.Closed += (_, _) => window = null;
            window.Show();
        }

        window.Activate();
    }

    /// <summary>A connection made from the settings, or null with the reason.</summary>
    public Connection? MakeConnection(out string? problem)
    {
        var (passphrase, token) = (Settings.GetSecret("passphrase"), Settings.GetSecret("github-token"));
        if (string.IsNullOrEmpty(passphrase) || string.IsNullOrEmpty(token) || !RepositoryName.TryParse(Settings.Get<string>("repository"), out var repository))
        {
            problem = Missing;
            return null;
        }

        problem = null;
        return new Connection(new Mailbox(Http, token, repository!), new Envelope(passphrase, repository!.ToString(), services.Clock), Name,
            async ice => await Peer.StartAsync(Path.Combine(Path.GetTempPath(), "Deck remote access", Guid.NewGuid().ToString("N")), ice),
            () => SharedFolders.Parse(Settings.Get<string>("shared")), () => Settings.Get<bool>("allow-push"), log);
    }

    /// <summary>The relay settings as WebRTC wants them.</summary>
    public string IceServersJson() =>
        IceServers.For(Settings.Get<string>("turn-url"), Settings.Get<string>("turn-username"), Settings.GetSecret("turn-password"));

    private void Restart()
    {
        accepting?.Cancel();
        accepting = null;
        IsRunning = false;
        if (!Settings.Get<bool>("accept"))
        {
            Status = "Off";
            return;
        }

        if (MakeConnection(out var problem) is not { } connection)
        {
            Status = problem!;
            return;
        }

        var stop = accepting = new CancellationTokenSource();
        connection.Changed += () =>
        {
            if (accepting == stop)
                Status = connection.Status;
        };
        IsRunning = true;
        _ = AcceptAsync(connection, stop);
    }

    private async Task AcceptAsync(Connection connection, CancellationTokenSource stop)
    {
        try
        {
            await connection.AcceptAsync(stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            log.Error("Remote access stopped accepting connections", e);
            if (accepting == stop)
                Status = "Remote access stopped. See Deck's log.";
        }
        finally
        {
            if (accepting == stop)
                IsRunning = false;
        }
    }
}

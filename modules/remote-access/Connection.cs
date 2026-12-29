using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deck.App.Platform;

namespace Deck.Modules.RemoteAccess;

/// <summary>One end of a WebRTC link, as <see cref="Connection"/> uses it.</summary>
public interface IPeer : IChannel, IAsyncDisposable
{
    Task<string> OfferAsync();
    Task<string> AnswerAsync(string offer);
    Task AcceptAsync(string answer);
    Task Opened { get; }
    event Action? Closed;
}

/// <summary>A link this PC made to another one, with what it can ask that PC for. Disposing it closes the link.</summary>
public sealed class Outgoing : IAsyncDisposable
{
    private readonly IPeer peer;

    public Outgoing(FileClient files, IPeer peer)
    {
        (Files, this.peer) = (files, peer);
        peer.Closed += files.Closed;
    }

    public FileClient Files { get; }

    public event Action? Closed
    {
        add => peer.Closed += value;
        remove => peer.Closed -= value;
    }

    public ValueTask DisposeAsync() => peer.DisposeAsync();
}

/// <summary>
/// Finds the other PC through the mailbox and makes the link: accepting connections to this PC, or connecting to another.
/// Every message is sealed with the passphrase; anything that does not open is ignored.
/// </summary>
public sealed class Connection(Mailbox mailbox, Envelope envelope, string name, Func<string, Task<IPeer>> peers,
    Func<SharedFolders> shared, Func<bool> allowPush, Log? log)
{
    public const string Waiting = "Waiting for connections";
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(5);

    private int? own;
    private long lastSeen;
    private IPeer? incoming;
    private FileServer? server;

    public string Status { get; private set; } = "Off";
    public string? ConnectedTo { get; private set; }
    public event Action? Changed;

    /// <summary>Accepts connections until cancelled, looking for offers every 5 seconds.</summary>
    public async Task AcceptAsync(CancellationToken ct)
    {
        Set(Waiting);
        try
        {
            while (true)
            {
                await PollOnceAsync(ct);
                await Task.Delay(Poll, ct);
            }
        }
        finally
        {
            if (incoming is { } peer)
                Closed(peer);
            Set("Off");
        }
    }

    /// <summary>Looks once for offers on this PC's issue. Problems go into <see cref="Status"/>, so the next look still happens.</summary>
    public async Task PollOnceAsync(CancellationToken ct)
    {
        try
        {
            own ??= await mailbox.OwnIssueAsync(name, ct);
            var failed = false;
            foreach (var (id, text) in await mailbox.ReadAsync(own.Value, lastSeen, ct))
            {
                lastSeen = Math.Max(lastSeen, id);
                if (incoming is null && envelope.Open(text) is { Kind: "offer" } letter)
                    failed |= !await AnswerAsync(id, letter.Body, ct);
            }

            // A failed answer stays on show until the next look.
            if (incoming is null && !failed)
                Set(Waiting);
        }
        catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
        {
            Set(e is RemoteException ? e.Message : $"Remote access hit a problem: {e.Message}");
        }
    }

    /// <summary>The other PCs in the repository.</summary>
    public async Task<IReadOnlyList<(int Issue, string Name)>> OthersAsync(CancellationToken ct) =>
        [.. (await mailbox.PcsAsync(ct)).Where(p => p.Name != name)];

    /// <summary>Connects to the PC whose issue this is. Its answer must come within a minute.</summary>
    public async Task<Outgoing> ConnectAsync(int issue, string iceServers, CancellationToken ct)
    {
        var mine = own ??= await mailbox.OwnIssueAsync(name, ct);
        var peer = await peers(iceServers);
        long? offered = null;
        try
        {
            var reference = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var offer = new JsonObject { ["from"] = mine, ["name"] = name, ["iceServers"] = JsonNode.Parse(iceServers), ["offer"] = await peer.OfferAsync(), ["ref"] = reference };
            offered = await mailbox.PostAsync(issue, envelope.Seal("offer", offer.ToJsonString()), ct);

            var after = 0L;
            for (var until = DateTime.UtcNow.AddMinutes(1); DateTime.UtcNow < until; await Task.Delay(TimeSpan.FromSeconds(2), ct))
            {
                foreach (var (id, text) in await mailbox.ReadAsync(mine, after, ct))
                {
                    after = Math.Max(after, id);
                    if (envelope.Open(text) is not { Kind: "answer" } letter || Body(letter.Body) is not { } answer || (string?)answer["ref"] != reference)
                        continue;

                    await peer.AcceptAsync((string)answer["answer"]!);
                    await peer.Opened.WaitAsync(TimeSpan.FromSeconds(30), ct);
                    await Forget(offered.Value, id);
                    return new Outgoing(new FileClient(peer), peer);
                }
            }

            throw new RemoteException("The other PC did not answer. Is Deck running there, with Accept connections on?");
        }
        catch (Exception e)
        {
            await peer.DisposeAsync();
            if (offered is { } posted)
                await Forget(posted);
            if (e is TimeoutException)
                throw new RemoteException("The link to the other PC could not be made.");
            throw;
        }
    }

    /// <summary>Answers an offer; false when that failed.</summary>
    private async Task<bool> AnswerAsync(long offered, string body, CancellationToken ct)
    {
        if (Body(body) is not { } offer || offer["from"] is null || offer["offer"] is null)
            return true;
        var who = (string?)offer["name"] ?? "another PC";
        IPeer? peer = null;
        long? answered = null;
        var adopted = false;
        try
        {
            peer = await peers(offer["iceServers"]?.ToJsonString() ?? "[]");
            var answer = new JsonObject { ["answer"] = await peer.AnswerAsync((string)offer["offer"]!), ["ref"] = (string?)offer["ref"] };
            answered = await mailbox.PostAsync((int)offer["from"]!, envelope.Seal("answer", answer.ToJsonString()), ct);
            await peer.Opened.WaitAsync(TimeSpan.FromSeconds(60), ct);
            adopted = true;
        }
        catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
        {
            Set(e switch
            {
                RemoteException => e.Message,
                TimeoutException => $"{who} did not finish connecting.",
                _ => $"{who} could not be answered: {e.Message}",
            });
            if (e is not RemoteException)
                log?.Error("Remote access could not answer a connection", e);
            await Forget(answered is { } posted ? [offered, posted] : [offered]);
            return false;
        }
        finally
        {
            if (!adopted && peer is not null)
                await peer.DisposeAsync();
        }

        incoming = peer;
        server = new FileServer(shared(), allowPush(), peer, log);
        ConnectedTo = who;
        peer.Closed += () => Closed(peer);
        Set($"Connected to {who}");
        await Forget(offered, answered!.Value);
        return true;
    }

    private void Closed(IPeer peer)
    {
        if (incoming != peer)
            return;
        server?.Dispose();
        (incoming, server, ConnectedTo) = (null, null, null);
        _ = peer.DisposeAsync().AsTask();
        Set(Waiting);
    }

    /// <summary>Removes the messages of a link once they have done their work. Failing to is not a problem for the link.</summary>
    private async Task Forget(params long[] comments)
    {
        foreach (var comment in comments)
        {
            try
            {
                await mailbox.DeleteAsync(comment, CancellationToken.None);
            }
            catch (RemoteException)
            {
            }
        }
    }

    private static JsonObject? Body(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void Set(string status)
    {
        if (Status == status)
            return;
        Status = status;
        Changed?.Invoke();
    }
}

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Deck.App.Platform;
using Deck.Core.Tests;
using Deck.Modules.RemoteAccess;

namespace Deck.Modules.Tests;

/// <summary>Two ends of a channel in memory. Messages arrive in order, on another thread, as they do over a real link.</summary>
public sealed class Pipe : IChannel
{
    private readonly Channel<string> queue = Channel.CreateUnbounded<string>();
    private Pipe? other;
    private Func<string, string> change = m => m;

    public event Action<string>? Received;

    public static (Pipe A, Pipe B) Pair(Func<string, string>? fromBToA = null)
    {
        var (a, b) = (new Pipe(), new Pipe());
        (a.other, b.other) = (b, a);
        if (fromBToA is not null)
            b.change = fromBToA;
        _ = a.DeliverAsync();
        _ = b.DeliverAsync();
        return (a, b);
    }

    public Task SendAsync(string json) => other!.queue.Writer.WriteAsync(change(json)).AsTask();

    private async Task DeliverAsync()
    {
        await foreach (var message in queue.Reader.ReadAllAsync())
            Received?.Invoke(message);
    }
}

public sealed class FileTransferTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly TempFolder temp = new();

    public FileTransferTests()
    {
        Directory.CreateDirectory(temp["shared/Docs"]);
        Directory.CreateDirectory(temp["here"]);
        temp.Write("shared/Docs/note.txt", "hello");
        temp.Write("shared/outside.txt", "no");
        File.WriteAllBytes(temp["shared/Docs/big.bin"], RandomNumberGenerator.GetBytes(200_000));
    }

    public void Dispose() => temp.Dispose();

    private (FileClient Client, FileServer Server) Connect(bool allowPush = false, Func<string, string>? fromServer = null)
    {
        var (near, far) = Pipe.Pair(fromServer);
        var server = new FileServer(SharedFolders.Parse(temp["shared/Docs"]), allowPush, far, new Log(temp["logs"]));
        return (new FileClient(near), server);
    }

    private sealed class Counter(Action<long>? each = null) : IProgress<long>
    {
        public long Last { get; private set; }
        public void Report(long value)
        {
            Last = value;
            each?.Invoke(value);
        }
    }

    [Fact]
    public async Task Listing_shows_the_other_PCs_folder()
    {
        var (client, _) = Connect();

        Assert.Equal(["Docs"], (await client.ListAsync("", None)).Select(e => e.Name));
        Assert.Equal(["big.bin", "note.txt"], (await client.ListAsync("Docs", None)).Select(e => e.Name));
    }

    [Fact]
    public async Task A_pulled_file_matches()
    {
        var (client, _) = Connect();
        var progress = new Counter();

        await client.PullAsync("Docs/big.bin", temp["here/big.bin"], progress, None);

        Assert.Equal(File.ReadAllBytes(temp["shared/Docs/big.bin"]), File.ReadAllBytes(temp["here/big.bin"]));
        Assert.Equal(200_000, progress.Last);
        Assert.False(File.Exists(temp["here/big.bin.part"]));
    }

    [Fact]
    public async Task A_pull_of_a_path_outside_is_refused_and_logged()
    {
        var (client, _) = Connect();

        var refusal = await Assert.ThrowsAsync<RemoteException>(() => client.PullAsync("Docs/../outside.txt", temp["here/x.txt"], null, None));

        Assert.Equal("That is not shared.", refusal.Message);
        Assert.False(File.Exists(temp["here/x.txt"]));
        Assert.False(File.Exists(temp["here/x.txt.part"]));
        Assert.Contains("Remote access refused get Docs/../outside.txt", File.ReadAllText(temp["logs/deck.log"]));
    }

    [Fact]
    public async Task A_damaged_pull_leaves_no_file()
    {
        var damaged = false;
        var (client, _) = Connect(fromServer: message =>
        {
            var node = JsonNode.Parse(message)!;
            if (damaged || node["chunk"] is null)
                return message;
            var bytes = Convert.FromBase64String((string)node["chunk"]!);
            bytes[10] ^= 0xFF;
            node["chunk"] = Convert.ToBase64String(bytes);
            damaged = true;
            return node.ToJsonString();
        });

        var problem = await Assert.ThrowsAsync<RemoteException>(() => client.PullAsync("Docs/big.bin", temp["here/big.bin"], null, None));

        Assert.Equal("The file arrived damaged.", problem.Message);
        Assert.Empty(Directory.GetFiles(temp["here"]));
    }

    [Fact]
    public async Task A_link_that_closes_ends_a_waiting_pull_and_leaves_no_file()
    {
        var (near, _) = Pipe.Pair();
        var client = new FileClient(near);
        var pull = client.PullAsync("Docs/big.bin", temp["here/big.bin"], null, None);

        await Task.Delay(100);
        client.Closed();

        Assert.Equal("The link to the other PC closed.", (await Assert.ThrowsAsync<RemoteException>(() => pull)).Message);
        Assert.Empty(Directory.GetFiles(temp["here"]));
        Assert.Equal("The link to the other PC closed.", (await Assert.ThrowsAsync<RemoteException>(() => client.ListAsync("", None))).Message);
    }

    [Fact]
    public async Task A_push_never_touches_a_part_file_that_is_already_there()
    {
        var (client, _) = Connect(allowPush: true);
        temp.Write("shared/Docs/new.txt.part", "keep");
        temp.Write("here/new.txt", "new");

        await Assert.ThrowsAsync<RemoteException>(() => client.PushAsync(temp["here/new.txt"], "Docs/new.txt", null, None));

        Assert.Equal("keep", temp.Read("shared/Docs/new.txt.part"));
        Assert.False(File.Exists(temp["shared/Docs/new.txt"]));
    }

    [Fact]
    public async Task A_cancelled_pull_leaves_no_file()
    {
        var (client, _) = Connect();
        using var cancel = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.PullAsync("Docs/big.bin", temp["here/big.bin"], new Counter(_ => cancel.Cancel()), cancel.Token));

        await Task.Delay(200);
        Assert.Empty(Directory.GetFiles(temp["here"]));
    }

    [Fact]
    public async Task A_cancelled_pull_ends_only_when_nothing_is_writing_the_file_any_more()
    {
        var (client, _) = Connect();
        using var cancel = new CancellationTokenSource();
        var writing = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.PullAsync("Docs/big.bin", temp["here/big.bin"], new Counter(_ =>
            {
                Volatile.Write(ref writing, true);
                cancel.Cancel();
                Thread.Sleep(300);
                Volatile.Write(ref writing, false);
            }), cancel.Token));

        Assert.False(Volatile.Read(ref writing));
    }

    [Fact]
    public async Task A_pull_never_overwrites_an_existing_file()
    {
        var (client, _) = Connect();
        temp.Write("here/note.txt", "mine");

        await Assert.ThrowsAsync<IOException>(() => client.PullAsync("Docs/note.txt", temp["here/note.txt"], null, None));

        Assert.Equal("mine", temp.Read("here/note.txt"));
        Assert.Single(Directory.GetFiles(temp["here"]));
        Assert.False(File.Exists(temp["here/note.txt.part"]));
    }

    [Fact]
    public async Task Push_is_refused_unless_allowed()
    {
        var (client, _) = Connect();
        temp.Write("here/new.txt", "new");

        var refusal = await Assert.ThrowsAsync<RemoteException>(() => client.PushAsync(temp["here/new.txt"], "Docs/new.txt", null, None));

        Assert.Equal("This PC does not take files.", refusal.Message);
        Assert.False(File.Exists(temp["shared/Docs/new.txt"]));
        Assert.Contains("Remote access refused put Docs/new.txt", File.ReadAllText(temp["logs/deck.log"]));
    }

    [Fact]
    public async Task A_pushed_file_arrives_when_allowed()
    {
        var (client, _) = Connect(allowPush: true);
        File.WriteAllBytes(temp["here/up.bin"], RandomNumberGenerator.GetBytes(150_000));
        var progress = new Counter();

        await client.PushAsync(temp["here/up.bin"], "Docs/up.bin", progress, None);

        Assert.Equal(File.ReadAllBytes(temp["here/up.bin"]), File.ReadAllBytes(temp["shared/Docs/up.bin"]));
        Assert.Equal(150_000, progress.Last);
        Assert.False(File.Exists(temp["shared/Docs/up.bin.part"]));
    }

    /// <summary>Holds up whoever answers, as a slow write would.</summary>
    private sealed class SlowChannel : IChannel
    {
        public event Action<string>? Received;
        public ManualResetEventSlim Answering { get; } = new();
        public volatile bool Busy;

        public Task SendAsync(string json)
        {
            Busy = true;
            Answering.Set();
            Thread.Sleep(300);
            Busy = false;
            return Task.CompletedTask;
        }

        public void Receive(string json) => Received?.Invoke(json);
    }

    [Fact]
    public async Task Closing_while_a_file_arrives_waits_for_the_piece_in_hand_and_leaves_no_file()
    {
        var channel = new SlowChannel();
        var server = new FileServer(SharedFolders.Parse(temp["shared/Docs"]), true, channel, null);
        var arriving = Task.Run(() => channel.Receive("""{"id":1,"op":"put","path":"Docs/new.bin","size":10}"""));
        Assert.True(channel.Answering.Wait(5000));

        server.Dispose();

        Assert.False(channel.Busy);
        await arriving;
        Assert.False(File.Exists(temp["shared/Docs/new.bin.part"]));
    }

    [Fact]
    public async Task A_push_never_overwrites_a_file_on_the_other_PC()
    {
        var (client, _) = Connect(allowPush: true);
        temp.Write("here/note.txt", "replacement");

        await Assert.ThrowsAsync<RemoteException>(() => client.PushAsync(temp["here/note.txt"], "Docs/note.txt", null, None));

        Assert.Equal("hello", temp.Read("shared/Docs/note.txt"));
    }
}

using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Deck.Modules.RemoteAccess;

/// <summary>Asks the other PC for its shared folders and files, and sends it files.</summary>
public sealed class FileClient
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly IChannel channel;
    private readonly ConcurrentDictionary<long, Action<JsonObject>> waiting = new();
    private readonly ConcurrentDictionary<long, Action<Exception>> failing = new();
    private long next;
    private bool closed;

    public FileClient(IChannel channel)
    {
        this.channel = channel;
        channel.Received += message =>
        {
            try
            {
                var answer = JsonNode.Parse(message)!.AsObject();
                if (waiting.TryGetValue((long)answer["id"]!, out var handle))
                    handle(answer);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NullReferenceException)
            {
            }
        };
    }

    /// <summary>Call when the link has closed: everything still waiting fails, and so does anything asked later.</summary>
    public void Closed()
    {
        closed = true;
        foreach (var id in failing.Keys)
        {
            if (failing.TryRemove(id, out var fail))
                fail(new RemoteException("The link to the other PC closed."));
        }
    }

    /// <summary>Waits for answers to one request; a closed link fails it.</summary>
    private void Wait(long id, Action<JsonObject> answer, Action<Exception> fail)
    {
        waiting[id] = answer;
        failing[id] = fail;
        if (closed)
            Closed();
    }

    private void Done(long id)
    {
        waiting.TryRemove(id, out _);
        failing.TryRemove(id, out _);
    }

    public async Task<IReadOnlyList<Entry>> ListAsync(string path, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref next);
        var done = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        Wait(id, a => done.TrySetResult(a), e => done.TrySetException(e));
        try
        {
            await Send(id, "list", path);
            var answer = await done.Task.WaitAsync(ct);
            ThrowIfRefused(answer);
            return answer["entries"].Deserialize<List<Entry>>(Web) ?? [];
        }
        finally
        {
            Done(id);
        }
    }

    /// <summary>Pulls a file into <paramref name="toFile"/>, which must not exist yet. Nothing is left behind when it fails.</summary>
    public async Task PullAsync(string path, string toFile, IProgress<long>? progress, CancellationToken ct)
    {
        if (File.Exists(toFile))
            throw new IOException($"{Path.GetFileName(toFile)} is already there.");

        var part = toFile + ".part";
        var id = Interlocked.Increment(ref next);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long size = -1;

        // Answers arrive on another thread. The file is closed only between two of them: Windows keeps a file open until a write to it has ended.
        var file = new Lock();
        var ended = false;
        Wait(id, answer =>
        {
            lock (file)
            {
                if (!ended)
                    Take(answer);
            }
        }, e => done.TrySetException(e));

        void Take(JsonObject answer)
        {
            try
            {
                if (answer["error"] is { } error)
                    done.TrySetException(new RemoteException((string)error!));
                else if (answer["size"] is { } given)
                    size = (long)given;
                else if (answer["chunk"] is { } chunk)
                {
                    var bytes = Convert.FromBase64String((string)chunk!);
                    stream.Write(bytes);
                    hash.AppendData(bytes);
                    progress?.Report(stream.Length);
                }
                else if (answer["sha256"] is { } sha)
                {
                    var good = stream.Length == size && Convert.ToHexString(hash.GetHashAndReset()).Equals((string)sha!, StringComparison.OrdinalIgnoreCase);
                    if (good)
                        done.TrySetResult();
                    else
                        done.TrySetException(new RemoteException("The file arrived damaged."));
                }
            }
            catch (Exception e) when (e is IOException or FormatException or ObjectDisposedException)
            {
                done.TrySetException(e is FormatException ? new RemoteException("The file arrived damaged.") : e);
            }
        }

        var finished = false;
        try
        {
            using (ct.Register(() => done.TrySetCanceled(ct)))
            {
                await Send(id, "get", path);
                try
                {
                    await done.Task;
                }
                catch (OperationCanceledException)
                {
                    _ = channel.SendAsync(new JsonObject { ["id"] = id, ["op"] = "cancel" }.ToJsonString());
                    throw;
                }
            }

            finished = true;
        }
        finally
        {
            Done(id);
            lock (file)
            {
                ended = true;
                stream.Dispose();
            }

            if (finished)
                File.Move(part, toFile, overwrite: false);
            else
                File.Delete(part);
        }
    }

    /// <summary>Sends a file to <paramref name="toPath"/> on the other PC, which must not have one of that name.</summary>
    public async Task PushAsync(string fromFile, string toPath, IProgress<long>? progress, CancellationToken ct)
    {
        await using var stream = new FileStream(fromFile, FileMode.Open, FileAccess.Read, FileShare.Read, FileServer.ChunkSize, useAsync: true);
        var id = Interlocked.Increment(ref next);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Wait(id, answer =>
        {
            if (answer["error"] is { } error)
            {
                ready.TrySetException(new RemoteException((string)error!));
                done.TrySetException(new RemoteException((string)error!));
            }
            else if (answer["ready"] is not null)
                ready.TrySetResult();
            else if (answer["done"] is not null)
                done.TrySetResult();
        }, e =>
        {
            ready.TrySetException(e);
            done.TrySetException(e);
        });

        try
        {
            await channel.SendAsync(new JsonObject { ["id"] = id, ["op"] = "put", ["path"] = toPath, ["size"] = stream.Length }.ToJsonString());
            await ready.Task.WaitAsync(ct);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[FileServer.ChunkSize];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                if (done.Task.IsCompleted)
                    break;
                hash.AppendData(buffer, 0, read);
                await channel.SendAsync(new JsonObject { ["id"] = id, ["chunk"] = Convert.ToBase64String(buffer, 0, read) }.ToJsonString());
                progress?.Report(stream.Position);
            }

            await channel.SendAsync(new JsonObject { ["id"] = id, ["sha256"] = Convert.ToHexString(hash.GetHashAndReset()) }.ToJsonString());
            await done.Task.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            _ = channel.SendAsync(new JsonObject { ["id"] = id, ["op"] = "cancel" }.ToJsonString());
            throw;
        }
        finally
        {
            Done(id);
        }
    }

    private Task Send(long id, string op, string path) =>
        channel.SendAsync(new JsonObject { ["id"] = id, ["op"] = op, ["path"] = path }.ToJsonString());

    private static void ThrowIfRefused(JsonObject answer)
    {
        if (answer["error"] is { } error)
            throw new RemoteException((string)error!);
    }
}

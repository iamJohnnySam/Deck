using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deck.App.Platform;

namespace Deck.Modules.RemoteAccess;

/// <summary>Answers the other PC's requests for the folders this PC shares. Every path goes through <see cref="SharedFolders"/>.</summary>
public sealed class FileServer : IDisposable
{
    public const int ChunkSize = 65_536;

    private readonly SharedFolders folders;
    private readonly bool allowPush;
    private readonly IChannel channel;
    private readonly Log? log;
    private readonly ConcurrentDictionary<long, CancellationTokenSource> sending = new();
    private readonly ConcurrentDictionary<long, Upload> receiving = new();

    // Messages may arrive on another thread than the one that closes this, and a file can be removed only when nothing is writing to it.
    private readonly Lock handling = new();
    private bool closed;

    public FileServer(SharedFolders folders, bool allowPush, IChannel channel, Log? log)
    {
        (this.folders, this.allowPush, this.channel, this.log) = (folders, allowPush, channel, log);
        channel.Received += OnReceived;
    }

    private sealed class Upload(string target, FileStream part, long size) : IDisposable
    {
        public string Target { get; } = target;
        public FileStream Part { get; } = part;
        public long Size { get; } = size;
        public IncrementalHash Hash { get; } = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        public void Dispose()
        {
            Part.Dispose();
            Hash.Dispose();
        }
    }

    public void Dispose()
    {
        channel.Received -= OnReceived;
        foreach (var send in sending.Values)
            send.Cancel();
        lock (handling)
        {
            closed = true;
            foreach (var id in receiving.Keys)
                Abandon(id);
        }
    }

    private void OnReceived(string message)
    {
        lock (handling)
        {
            if (!closed)
                Handle(message);
        }
    }

    private void Handle(string message)
    {
        long id = 0;
        try
        {
            var request = JsonNode.Parse(message)!.AsObject();
            id = (long)request["id"]!;
            if (receiving.ContainsKey(id))
            {
                Receive(id, request);
                return;
            }

            var path = (string?)request["path"] ?? "";
            switch ((string?)request["op"])
            {
                case "list":
                    Answer(id, new JsonObject { ["entries"] = JsonSerializer.SerializeToNode(folders.List(path)) });
                    break;
                case "get" when folders.Resolve(path) is { } file && File.Exists(file):
                    var cancel = sending[id] = new CancellationTokenSource();
                    _ = SendFileAsync(id, file, cancel.Token);
                    break;
                case "get":
                    Refuse(id, "get", path, "That is not shared.");
                    break;
                case "put" when !allowPush:
                    Refuse(id, "put", path, "This PC does not take files.");
                    break;
                case "put" when folders.Resolve(path) is { } target && Directory.Exists(Path.GetDirectoryName(target)) && !Directory.Exists(target):
                    if (File.Exists(target))
                    {
                        Answer(id, new JsonObject { ["error"] = "A file with that name is already there." });
                        break;
                    }

                    // The part file is checked like any other path, and never replaces anything that is there.
                    if (folders.Resolve(path + ".part") is null || File.Exists(target + ".part") || Directory.Exists(target + ".part"))
                    {
                        Answer(id, new JsonObject { ["error"] = "A file with that name is already there." });
                        break;
                    }

                    receiving[id] = new Upload(target, new FileStream(target + ".part", FileMode.CreateNew, FileAccess.Write, FileShare.None), (long)request["size"]!);
                    Answer(id, new JsonObject { ["ready"] = true });
                    break;
                case "put":
                    Refuse(id, "put", path, "That is not shared.");
                    break;
                case "cancel":
                    if (sending.TryRemove(id, out var stop))
                        stop.Cancel();
                    break;
                default:
                    Answer(id, new JsonObject { ["error"] = "Deck on this PC does not know that request." });
                    break;
            }
        }
        catch (RemoteException e)
        {
            Answer(id, new JsonObject { ["error"] = e.Message });
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NullReferenceException)
        {
            Answer(id, new JsonObject { ["error"] = "Deck on this PC could not read that request." });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Abandon(id);
            Answer(id, new JsonObject { ["error"] = "This PC could not read or write that file." });
        }
    }

    private void Receive(long id, JsonObject message)
    {
        var upload = receiving[id];
        if (message["chunk"] is { } chunk)
        {
            var bytes = Convert.FromBase64String((string)chunk!);
            upload.Part.Write(bytes);
            upload.Hash.AppendData(bytes);
            if (upload.Part.Length > upload.Size)
                Fail("The file was bigger than it said.");
            return;
        }

        if (message["sha256"] is { } sha)
        {
            var good = upload.Part.Length == upload.Size && Convert.ToHexString(upload.Hash.GetHashAndReset()).Equals((string)sha!, StringComparison.OrdinalIgnoreCase);
            receiving.TryRemove(id, out _);
            upload.Dispose();
            if (!good)
            {
                File.Delete(upload.Target + ".part");
                Answer(id, new JsonObject { ["error"] = "The file arrived damaged." });
                return;
            }

            File.Move(upload.Target + ".part", upload.Target, overwrite: false);
            Answer(id, new JsonObject { ["done"] = true });
            return;
        }

        // A cancel, or anything else while a file is arriving, ends it.
        Abandon(id);

        void Fail(string why)
        {
            Abandon(id);
            Answer(id, new JsonObject { ["error"] = why });
        }
    }

    private void Abandon(long id)
    {
        if (!receiving.TryRemove(id, out var upload))
            return;
        upload.Dispose();
        try
        {
            File.Delete(upload.Target + ".part");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log?.Error("Remote access could not remove a part file", e);
        }
    }

    private async Task SendFileAsync(long id, string file, CancellationToken ct)
    {
        try
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, ChunkSize, useAsync: true);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await channel.SendAsync(new JsonObject { ["id"] = id, ["size"] = stream.Length }.ToJsonString());
            var buffer = new byte[ChunkSize];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await channel.SendAsync(new JsonObject { ["id"] = id, ["chunk"] = Convert.ToBase64String(buffer, 0, read) }.ToJsonString());
            }

            await channel.SendAsync(new JsonObject { ["id"] = id, ["sha256"] = Convert.ToHexString(hash.GetHashAndReset()) }.ToJsonString());
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Answer(id, new JsonObject { ["error"] = "This PC could not read that file." });
        }
        finally
        {
            sending.TryRemove(id, out _);
        }
    }

    private void Refuse(long id, string op, string path, string why)
    {
        log?.Error($"Remote access refused {op} {path}");
        Answer(id, new JsonObject { ["error"] = why });
    }

    private void Answer(long id, JsonObject answer)
    {
        answer["id"] = id;
        _ = channel.SendAsync(answer.ToJsonString());
    }
}

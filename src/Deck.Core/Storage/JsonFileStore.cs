using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Deck.Core.Storage;

public sealed record LoadResult<T>(T Value, string? DamagedCopyPath);

/// <summary>Reads and writes JSON files under one folder without ever leaving a half-written file.</summary>
public sealed class JsonFileStore(string root, TimeProvider clock)
{
    public const string DamagedMarker = ".damaged-";

    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Lock gate = new();

    /// <summary>Held while a file is written, so that the sync can check a file and replace it in one step.</summary>
    internal Lock Gate => gate;

    /// <summary>Raised after a save, with the relative path.</summary>
    public event Action<string>? Saved;

    /// <summary>Raised when a damaged file has been set aside, with the relative path.</summary>
    public event Action<string>? Damaged;

    /// <summary>A missing file gives defaults. A damaged one is set aside, never overwritten.</summary>
    public LoadResult<T> Load<T>(string relativePath) where T : new()
    {
        var path = Path.Combine(root, relativePath);
        string copy;
        lock (gate)
        {
            if (!File.Exists(path))
                return new(new T(), null);

            try
            {
                if (JsonSerializer.Deserialize<T>(AtomicFile.WaitWhileInUse(() => File.ReadAllText(path)), Options) is { } value)
                    return new(value, null);
            }
            catch (JsonException)
            {
            }

            copy = SetAside(path, clock);
        }

        Damaged?.Invoke(relativePath);
        return new(new T(), copy);
    }

    public void Save<T>(string relativePath, T value)
    {
        lock (gate)
            AtomicFile.Write(Path.Combine(root, relativePath), JsonSerializer.SerializeToUtf8Bytes(value, Options));
        Saved?.Invoke(relativePath);
    }

    internal static string SetAside(string path, TimeProvider clock)
    {
        var stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
        var stamp = clock.GetLocalNow().ToString("yyyyMMdd-HHmmss");
        var copy = $"{stem}{DamagedMarker}{stamp}.json";
        for (var i = 2; File.Exists(copy); i++)
            copy = $"{stem}{DamagedMarker}{stamp}-{i}.json";
        File.Move(path, copy);
        return copy;
    }
}

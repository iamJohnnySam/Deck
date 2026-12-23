namespace Deck.Core.Storage;

/// <summary>Writes a complete file beside the target, then swaps it in.</summary>
public static class AtomicFile
{
    public const string TemporaryExtension = ".tmp";

    public static void Write(string path, ReadOnlySpan<byte> content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + TemporaryExtension;
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }
}

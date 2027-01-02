using System.IO;
using System.Security.Cryptography;

namespace Deck.Modules.VideoDownloader;

/// <summary>The add-on for Edge, which Deck writes to a folder of its own with the key for this PC.</summary>
public sealed class EdgeAddOn(string root)
{
    private const string Prefix = "edge/";
    private string KeyFile => Path.Combine(root, "browser-key.txt");
    private string ConnectedFile => Path.Combine(root, "browser-connected.txt");

    public string Folder { get; } = Path.Combine(root, "Deck for Edge");

    /// <summary>True once the add-on has been in touch.</summary>
    public bool WasConnected => File.Exists(ConnectedFile);

    public void RememberConnected() => File.WriteAllText(ConnectedFile, "");

    /// <summary>The key of this PC, made the first time.</summary>
    public string Key()
    {
        if (File.Exists(KeyFile) && File.ReadAllText(KeyFile).Trim() is { Length: 64 } kept)
            return kept;
        Directory.CreateDirectory(root);
        var key = RandomNumberGenerator.GetHexString(64, lowercase: true);
        File.WriteAllText(KeyFile, key);
        return key;
    }

    /// <summary>Writes the add-on's files, over those of an earlier version.</summary>
    public void Write(int port)
    {
        Directory.CreateDirectory(Folder);
        var assembly = typeof(EdgeAddOn).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            using var from = assembly.GetManifestResourceStream(name)!;
            using var to = File.Create(Path.Combine(Folder, name[Prefix.Length..]));
            from.CopyTo(to);
        }

        File.WriteAllText(Path.Combine(Folder, "config.js"), $"""
            // Written by Deck for this PC. Do not share it.
            export const deck = "http://127.0.0.1:{port}";
            export const key = "{Key()}";

            """);
    }

    /// <summary>Brings an add-on that was set up before to this version.</summary>
    public void Refresh(int port)
    {
        if (Directory.Exists(Folder))
            Write(port);
    }
}

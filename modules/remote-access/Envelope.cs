using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Deck.Modules.RemoteAccess;

/// <summary>One message between the PCs, as it was sealed.</summary>
public sealed record Letter(string Id, DateTimeOffset At, string Kind, string Body);

/// <summary>
/// Seals messages with a key from the passphrase, so only a PC that has it can read or make them. A message that was changed,
/// is more than two minutes off, or was opened before is ignored, so one copied from the repository cannot be used again.
/// </summary>
public sealed class Envelope
{
    private const string Prefix = "deck1:";
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(2);

    private readonly byte[] key;
    private readonly TimeProvider clock;
    private readonly Dictionary<string, DateTimeOffset> seen = [];
    private readonly Lock gate = new();

    public Envelope(string passphrase, string repository, TimeProvider clock)
    {
        key = Rfc2898DeriveBytes.Pbkdf2(passphrase, Encoding.UTF8.GetBytes(repository.ToLowerInvariant()), 600_000, HashAlgorithmName.SHA256, 32);
        this.clock = clock;
    }

    private sealed record Sealed(string Id, DateTimeOffset At, string Kind, string Body);

    public string Seal(string kind, string body)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(new Sealed(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), clock.GetUtcNow(), kind, body));
        var sealedBytes = new byte[12 + plain.Length + 16];
        var nonce = sealedBytes.AsSpan(0, 12);
        RandomNumberGenerator.Fill(nonce);
        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, plain, sealedBytes.AsSpan(12, plain.Length), sealedBytes.AsSpan(12 + plain.Length));
        return Prefix + Convert.ToBase64String(sealedBytes);
    }

    /// <summary>The letter, or null when it is not one this PC should act on.</summary>
    public Letter? Open(string text)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal))
            return null;
        try
        {
            var bytes = Convert.FromBase64String(text[Prefix.Length..]);
            if (bytes.Length < 12 + 16)
                return null;
            var plain = new byte[bytes.Length - 28];
            using (var aes = new AesGcm(key, 16))
                aes.Decrypt(bytes.AsSpan(0, 12), bytes.AsSpan(12, plain.Length), bytes.AsSpan(12 + plain.Length), plain);
            if (JsonSerializer.Deserialize<Sealed>(plain) is not { Id: not null, Kind: not null, Body: not null } letter)
                return null;

            var now = clock.GetUtcNow();
            if ((now - letter.At).Duration() > Window)
                return null;
            lock (gate)
            {
                foreach (var old in seen.Where(s => now - s.Value > Window * 2).Select(s => s.Key).ToList())
                    seen.Remove(old);
                if (!seen.TryAdd(letter.Id, letter.At))
                    return null;
            }

            return new(letter.Id, letter.At, letter.Kind, letter.Body);
        }
        catch (Exception e) when (e is FormatException or CryptographicException or JsonException)
        {
            return null;
        }
    }
}

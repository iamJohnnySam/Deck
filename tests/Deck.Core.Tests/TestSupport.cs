using Deck.Core.Apps;
namespace Deck.Core.Tests;

public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("deck-tests-").FullName;
    public string this[string relative] => System.IO.Path.Combine(Path, relative);

    public void Write(string relative, string content)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(this[relative])!);
        File.WriteAllText(this[relative], content);
    }

    public string Read(string relative) => File.ReadAllText(this[relative]);
    public bool Has(string relative) => File.Exists(this[relative]);

    /// <summary>What a test started may still be closing a file when the test ends, so this tries for up to 15 seconds: a busy build machine can need more than 2.</summary>
    public void Dispose()
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                Directory.Delete(Path, true);
                return;
            }
            catch (Exception e) when (tries < 300 && e is (IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(50);
            }
        }
    }
}

public sealed class ManualClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Now.UtcTicks;
}

public sealed class FakeSecrets : ISecretStore
{
    private readonly Dictionary<(string, string), string> values = [];

    public string? Get(string appId, string key) => values.GetValueOrDefault((appId, key));
    public void Set(string appId, string key, string value) => values[(appId, key)] = value;
    public void Delete(string appId, string key) => values.Remove((appId, key));
}

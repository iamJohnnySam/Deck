namespace Deck.App.Platform;

/// <summary>A small local log for problems. It never holds the contents of notes or settings.</summary>
public sealed class Log(string folder)
{
    private const long MaximumSize = 1_000_000;
    private readonly Lock gate = new();

    public void Error(string what, Exception? e = null)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, "deck.log");
                if (File.Exists(file) && new FileInfo(file).Length > MaximumSize)
                    File.Move(file, Path.Combine(folder, "deck.old.log"), overwrite: true);
                File.AppendAllText(file, $"{DateTimeOffset.Now:O} {what}{(e is null ? "" : Environment.NewLine + e)}{Environment.NewLine}");
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // Failing to log must not cause a second failure.
        }
    }
}

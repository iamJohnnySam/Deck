namespace Deck.App.Platform;

/// <summary>
/// "Deck.exe --add &lt;zip, folder or app id&gt;" asks the running Deck to show that app's add review. The request waits in the data
/// folder, and the second Deck signals the first, as it does to open the toolbar.
/// </summary>
public static class AddRequests
{
    public const string Argument = "--add";
    private const string FileName = "add-requests.txt";

    public static string? Value(string[] args) => Array.IndexOf(args, Argument) is var at && at >= 0 && at + 1 < args.Length ? args[at + 1] : null;

    /// <summary>A zip or folder that exists becomes its full path, so the running Deck finds it; anything else is taken as an app id.</summary>
    public static string Resolve(string value, string startedIn)
    {
        var path = Path.GetFullPath(value, startedIn);
        return File.Exists(path) || Directory.Exists(path) ? path : value;
    }

    public static void Write(string root, string value)
    {
        Directory.CreateDirectory(root);
        for (var tries = 0; ; tries++)
        {
            try
            {
                File.AppendAllText(Path.Combine(root, FileName), value + Environment.NewLine);
                return;
            }
            catch (IOException) when (tries < 20)
            {
                Thread.Sleep(50); // Another Deck is writing or taking requests.
            }
        }
    }

    /// <summary>Every waiting request, once. The file is moved aside before it is read, so one written meanwhile waits for the next time.</summary>
    public static IReadOnlyList<string> Take(string root)
    {
        var file = Path.Combine(root, FileName);
        var taken = Path.Combine(root, $"add-requests.{Guid.NewGuid():N}.txt");
        try
        {
            File.Move(file, taken);
        }
        catch (Exception e) when (e is FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            return [];
        }

        var lines = File.ReadAllLines(taken).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        File.Delete(taken);
        return lines;
    }
}

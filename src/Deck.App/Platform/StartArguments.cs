namespace Deck.App.Platform;

public static class StartArguments
{
    private static readonly string[] Folders = ["--data-folder", "--update-source"];

    /// <summary>Makes the folders among the arguments full, so that they stay right when Deck's working folder changes.</summary>
    public static string[] WithFullPaths(string[] args, string startedIn) =>
        [.. args.Select((a, i) => i > 0 && Folders.Contains(args[i - 1]) ? Path.GetFullPath(a, startedIn) : a)];
}

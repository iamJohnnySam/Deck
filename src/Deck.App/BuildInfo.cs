using System.Reflection;

namespace Deck.App;

/// <summary>What was fixed when Deck was built. A fork sets its own in Directory.Build.props.</summary>
public static class BuildInfo
{
    private static readonly Dictionary<string, string?> Values =
        typeof(BuildInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(a => a.Key, a => a.Value);

    public static string Version { get; } = typeof(BuildInfo).Assembly.GetName().Version!.ToString(3);

    /// <summary>The project's address on GitHub, without a slash at the end.</summary>
    public static string Repository { get; } = Values["DeckRepository"]!;

    /// <summary>The GitHub App that people sign in to with their browser, or empty when this build has none. It is public.</summary>
    public static string GitHubClientId { get; } = Values["DeckGitHubClientId"] ?? "";

    /// <summary>That app's name in its address, github.com/apps/name.</summary>
    public static string GitHubAppName { get; } = Values["DeckGitHubAppName"] ?? "";
}

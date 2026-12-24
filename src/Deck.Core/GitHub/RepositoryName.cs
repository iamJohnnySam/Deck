using System.Text.RegularExpressions;

namespace Deck.Core.GitHub;

/// <summary>Which repository, such as "owner/name".</summary>
public sealed partial record RepositoryName(string Owner, string Name)
{
    /// <summary>Accepts "owner/name", or any address on github.com inside the repository.</summary>
    public static bool TryParse(string? text, out RepositoryName? repository)
    {
        var match = Address().Match(text?.Trim() ?? "");
        if (!match.Success)
            match = Short().Match(text?.Trim() ?? "");
        var name = match.Groups["name"].Value;
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        repository = match.Success && name is not ("" or "." or "..") ? new(match.Groups["owner"].Value, name) : null;
        return repository is not null;
    }

    public override string ToString() => $"{Owner}/{Name}";

    [GeneratedRegex(@"^(?<owner>[A-Za-z0-9][A-Za-z0-9_-]*)/(?<name>[A-Za-z0-9._-]+)$")]
    private static partial Regex Short();

    [GeneratedRegex(@"^(?:(?:https?://)?(?:www\.)?github\.com/|git@github\.com:)(?<owner>[A-Za-z0-9][A-Za-z0-9_-]*)/(?<name>[A-Za-z0-9._-]+)(?:[/?#].*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Address();
}

using System.Text.Json;
using System.Text.RegularExpressions;

namespace Deck.Core.Apps;

/// <summary>
/// One build in a builds list. File is null for one that comes with Deck and is listed only as a record. Deck is the Deck version a
/// module was made for.
/// </summary>
public sealed record AppBuild(string Id, string Name, AppKind Kind, string Version, string? File, string? Sha256, string? Deck);

/// <summary>Reads builds lists such as modules/builds.json, and picks what an installed app can be updated to.</summary>
public static partial class AppBuilds
{
    /// <summary>Leaves out each build that is wrong, and says why, so one bad entry does not hide the others.</summary>
    /// <param name="listLocation">Where the list was read from, a web address or a file, to find the files it names.</param>
    public static IReadOnlyList<AppBuild> Parse(string json, string listLocation, out IReadOnlyList<string> problems)
    {
        List<string> found = [];
        problems = found;
        List<AppBuild> builds = [];
        try
        {
            using var document = JsonDocument.Parse(json, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("builds", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                found.Add("A builds list must hold { \"builds\": [ ... ] }.");
                return builds;
            }

            var number = 0;
            foreach (var item in list.EnumerateArray())
            {
                number++;
                if (Read(item, listLocation, out var problem) is { } build)
                    builds.Add(build);
                else
                    found.Add($"Build {number}: {problem}");
            }
        }
        catch (JsonException e)
        {
            found.Add($"The builds list is not valid JSON: {e.Message}");
        }

        return builds;
    }

    /// <summary>True when candidate is a later version, compared as numbers part by part. A version that cannot be read is never newer.</summary>
    public static bool IsNewer(string candidate, string installed) =>
        Number(candidate) is { } a && Number(installed) is { } b && a > b;

    /// <summary>The newest build an app can be updated to, or null. A module build counts only when it was made for the running Deck.</summary>
    public static AppBuild? Offer(IEnumerable<AppBuild> builds, string id, string installed, string runningDeck) =>
        builds.Where(b => b.Id == id && b.File is not null && IsNewer(b.Version, installed) && (b.Kind != AppKind.Module || b.Deck == runningDeck))
            .MaxBy(b => Number(b.Version));

    private static AppBuild? Read(JsonElement item, string listLocation, out string? problem)
    {
        problem = null;
        string? Text(string name) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()!.Trim() is { Length: > 0 } t ? t : null
            : null;

        var id = Text("id");
        if (id is null || !AppDescriptor.IsValidId(id))
            return Fail(out problem, "id is missing, or not one Deck allows.");
        var name = Text("name") ?? id;
        AppKind? kind = Text("type") switch { "panel" => AppKind.Panel, "window" => AppKind.Window, "module" => AppKind.Module, _ => null };
        if (kind is null)
            return Fail(out problem, $"{id}: type must be panel, window or module.");
        var version = Text("version");
        // Only numbers, as the version is part of a download's file name.
        if (version is null || !PlainVersion().IsMatch(version))
            return Fail(out problem, $"{id}: version must be numbers such as 1.2.0.");
        var deck = Text("deck");
        if (kind == AppKind.Module && (deck is null || Number(deck) is null))
            return Fail(out problem, $"{id}: deck, the Deck version a module was made for, is missing.");

        var file = Text("file");
        var sha256 = Text("sha256")?.ToLowerInvariant();
        if (file is not null)
        {
            if (sha256 is null || !sha256.All(char.IsAsciiHexDigitLower))
                return Fail(out problem, $"{id}: sha256 is missing, so a download could not be checked.");
            file = Resolve(file, listLocation);
            if (file is null)
                return Fail(out problem, $"{id}: file must be a web address, or on the web for a list on the web.");
        }

        return new(id, name, kind.Value, version, file, file is null ? null : sha256, deck);
    }

    private static AppBuild? Fail(out string? problem, string text)
    {
        problem = text;
        return null;
    }

    private static string? Resolve(string file, string listLocation)
    {
        if (IsWeb(listLocation))
        {
            if (!Uri.TryCreate(new Uri(listLocation), file, out var address))
                return null;
            return IsWeb(address.AbsoluteUri) ? address.AbsoluteUri : null;
        }

        try
        {
            return IsWeb(file) ? file : Path.GetFullPath(file, Path.GetDirectoryName(Path.GetFullPath(listLocation))!);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    public static bool IsWeb(string location) =>
        Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http";

    [GeneratedRegex(@"^\d{1,9}(\.\d{1,9}){1,3}$")]
    private static partial Regex PlainVersion();

    private static System.Version? Number(string text)
    {
        var plain = text.Split('-', '+')[0];
        if (!System.Version.TryParse(plain, out var v))
            return null;
        return new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
    }
}

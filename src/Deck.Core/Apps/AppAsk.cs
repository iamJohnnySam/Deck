namespace Deck.Core.Apps;

/// <summary>Says in plain words what an app asks for.</summary>
public static class AppAsk
{
    public static IReadOnlyList<string> Describe(AppDescriptor app, IReadOnlyList<string>? agreed = null)
    {
        bool IsNew(string ask) => agreed is not null && !agreed.Contains(ask);
        List<string> lines = [.. app.Asks.Where(a => Words(a) is not null).Select(a => (IsNew(a) ? "New: " : "") + Words(a))];
        var hosts = app.Asks.Where(a => a.StartsWith("host:", StringComparison.Ordinal)).ToList();
        if (hosts.Count > 0)
            lines.Add($"{(hosts.Any(IsNew) ? "New: " : "")}Use the internet, only at {string.Join(", ", hosts.Select(h => h["host:".Length..]))}");
        return lines;
    }

    private static string? Words(string ask) => ask switch
    {
        "storage" => "Save data, kept in your save folder",
        "notifications" => "Show notifications",
        "links" => "Open web links in your browser",
        "program" => "Run as a program on this PC",
        "module" => "Run inside Deck, with no limits",
        _ => null,
    };
}

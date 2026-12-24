using System.Text.Json;
using Deck.Core.Storage;

namespace Deck.Core.Apps;

/// <summary>What Deck does for a panel app's page.</summary>
public interface IPanelHost
{
    IReadOnlyDictionary<string, string> Theme { get; }
    void Notify(string title, string text);

    /// <summary>Returns a message when the link could not be opened.</summary>
    string? OpenLink(string address);
}

/// <summary>Answers what a panel app's page asks of Deck, and refuses what the app did not declare.</summary>
public sealed class PanelBridge(AppManifest app, AppSettings settings, JsonFileStore data, IPanelHost host, TimeProvider clock)
{
    public const int MaxDataBytes = 1_000_000;
    private const int NoticesPerMinute = 10;
    private readonly Queue<DateTimeOffset> notices = [];

    private string DataFile => $"apps/{app.Id}/data.json";

    /// <summary>Takes one message from the page and returns the reply to send back. Never throws.</summary>
    public string Handle(string message)
    {
        var id = 0;
        try
        {
            using var request = JsonDocument.Parse(message);
            var root = request.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var number) || number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out id))
                throw new RefusedException("Deck did not understand this message.");
            var args = root.TryGetProperty("args", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToArray() : [];
            var method = root.TryGetProperty("method", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString()! : "";
            return JsonSerializer.Serialize(new { id, value = Run(method, args) });
        }
        catch (RefusedException e)
        {
            return JsonSerializer.Serialize(new { id, error = e.Message });
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return JsonSerializer.Serialize(new { id, error = $"Deck could not do this: {e.Message}" });
        }
    }

    /// <summary>A secret's value is never sent, only that it changed.</summary>
    public string SettingChanged(string key) =>
        Event("setting", new { key, value = Readable.Any(s => s.Key == key) ? settings.Get<JsonElement>(key) : (JsonElement?)null });

    public string ThemeChanged() => Event("theme", host.Theme);

    public static string Action(string id) => Event("action", id);

    private IEnumerable<SettingDefinition> Readable => app.Settings.Where(s => s.Type != SettingType.Secret);

    private static string Event(string name, object value) => JsonSerializer.Serialize(new { @event = name, data = value });

    private object? Run(string method, JsonElement[] args)
    {
        switch (method)
        {
            case "theme":
                return host.Theme;
            case "settings.all":
                return Readable.ToDictionary(s => s.Key, s => settings.Get<JsonElement>(s.Key));
            case "settings.get":
                return settings.Get<JsonElement>(Text(args, 0));
            case "secrets.get":
                return settings.GetSecret(Text(args, 0));
            case "storage.keys":
                Require("storage");
                return LoadData().Keys;
            case "storage.get":
                Require("storage");
                return LoadData().TryGetValue(Text(args, 0), out var saved) ? saved : null;
            case "storage.set":
                Require("storage");
                SaveData(Text(args, 0), args.Length > 1 ? args[1].Clone() : throw new RefusedException("A value to save is missing."));
                return null;
            case "storage.remove":
                Require("storage");
                SaveData(Text(args, 0), null);
                return null;
            case "notify":
                Require("notifications");
                Notify(Text(args, 0), args.Length > 1 ? Text(args, 1) : "");
                return null;
            case "openLink":
                Require("links");
                OpenLink(Text(args, 0));
                return null;
            default:
                throw new RefusedException($"Deck has no \"{method}\".");
        }
    }

    private void Require(string permission)
    {
        if (!app.Permissions.Contains(permission))
            throw new RefusedException($"Add \"{permission}\" to permissions in deck.json to use this.");
    }

    private static string Text(JsonElement[] args, int index) =>
        index < args.Length && args[index].ValueKind == JsonValueKind.String
            ? args[index].GetString()!
            : throw new RefusedException($"Argument {index + 1} must be text.");

    /// <summary>Read each time, because a sync can replace the file.</summary>
    private Dictionary<string, JsonElement> LoadData() => data.Load<Dictionary<string, JsonElement>>(DataFile).Value;

    private void SaveData(string key, JsonElement? value)
    {
        var all = LoadData();
        if (value is { } given)
            all[key] = given;
        else if (!all.Remove(key))
            return;
        if (JsonSerializer.SerializeToUtf8Bytes(all, JsonFileStore.Options).Length > MaxDataBytes)
            throw new RefusedException("An app can save at most 1 MB. Remove something first.");
        data.Save(DataFile, all);
    }

    private void Notify(string title, string text)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new RefusedException("A notification needs a title.");
        var now = clock.GetUtcNow();
        while (notices.TryPeek(out var oldest) && now - oldest > TimeSpan.FromMinutes(1))
            notices.Dequeue();
        if (notices.Count >= NoticesPerMinute)
            throw new RefusedException($"At most {NoticesPerMinute} notifications a minute.");
        notices.Enqueue(now);

        // The app's name comes first, so no app can pass itself off as Deck or another app.
        host.Notify($"{app.Name}: {Shorten(title, 60)}", Shorten(text, 200));
    }

    private void OpenLink(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new RefusedException("Only http and https links can be opened.");
        if (host.OpenLink(uri.AbsoluteUri) is { } problem)
            throw new RefusedException(problem);
    }

    private static string Shorten(string text, int longest) => text.Length <= longest ? text : text[..longest] + "...";

    private sealed class RefusedException(string message) : Exception(message);
}

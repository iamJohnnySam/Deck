using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Deck.Core.Settings;

namespace Deck.Core.Apps;

/// <summary>What an added app says about itself in deck.json.</summary>
public sealed partial record AppManifest(
    string Id, string Name, string Version, string Author, AppKind Kind, string Entry, string? Icon,
    IReadOnlyList<string> Permissions, IReadOnlyList<string> Network,
    IReadOnlyList<AppAction> Actions, IReadOnlyList<SettingDefinition> Settings)
{
    public static IReadOnlyList<string> KnownPermissions { get; } = ["storage", "notifications", "links"];

    /// <summary>What the user agrees to. Running as a program or inside Deck counts, so a web page app cannot quietly become one.</summary>
    public AppDescriptor Describe(string folder) => new(Id, Name, Kind, "\uEA86", Actions, Settings)
    {
        Asks = [.. Kind switch { AppKind.Window => ["program"], AppKind.Module => ["module"], _ => Array.Empty<string>() }, .. Permissions, .. Network.Select(h => $"host:{h}")],
        Version = Version,
        About = Author.Length == 0 ? $"Version {Version}" : $"Version {Version} by {Author}",
        IconFile = Icon is null ? null : Path.Combine(folder, Icon),
    };

    public string UpdateFrom(string oldVersion) => $"Version {oldVersion} to {Version}" + (Author.Length == 0 ? "" : $", by {Author}");

    /// <summary>Returns null when anything is wrong, with every problem listed so an author can fix them together.</summary>
    public static AppManifest? Parse(string json, out IReadOnlyList<string> problems)
    {
        var reader = new Reader();
        problems = reader.Problems;
        try
        {
            using var document = JsonDocument.Parse(json, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                var manifest = reader.Read(document.RootElement);
                return reader.Problems.Count == 0 ? manifest : null;
            }

            reader.Problems.Add("deck.json must hold one object in { }.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            reader.Problems.Clear();
            reader.Problems.Add($"deck.json is not valid JSON: {e.Message}");
        }

        return null;
    }

    private sealed class Reader
    {
        public List<string> Problems { get; } = [];

        public AppManifest Read(JsonElement root)
        {
            if (!root.TryGetProperty("manifestVersion", out var format) || format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out var number) || number != 1)
                Problems.Add("manifestVersion must be 1.");

            var id = Text(root, "id", "id", 64);
            if (id is not null && !AppDescriptor.IsValidId(id))
                Problems.Add("id may only use lowercase letters, digits, dots and hyphens, such as com.example.timer.");

            AppKind? kind = Text(root, "type", "type", 20) switch
            {
                "panel" => AppKind.Panel,
                "window" => AppKind.Window,
                "module" => AppKind.Module,
                null => null,
                _ => Refuse("type must be panel, window or module."),
            };

            return new(
                id ?? "",
                Name(root),
                Text(root, "version", "version", 40) ?? "",
                Text(root, "author", "author", 100, required: false) ?? "",
                kind ?? AppKind.Panel,
                FilePath(root, "entry", required: true, kind switch
                {
                    AppKind.Panel => [".html", ".htm"],
                    AppKind.Window => [".exe", ".cmd"],
                    AppKind.Module => [".dll"],
                    _ => [],
                }) ?? "",
                FilePath(root, "icon", required: false, [".png", ".jpg", ".ico"]),
                Words(root, "permissions", KnownPermissions.Contains, $"permissions may only list {string.Join(", ", KnownPermissions)}."),
                Words(root, "network", h => h.Length <= 253 && HostName().IsMatch(h), "network may only list full host names in lowercase, such as api.example.com."),
                Actions(root),
                Settings(root));
        }

        private string Name(JsonElement root)
        {
            var name = Text(root, "name", "name", 60) ?? "";
            if (name.Equals("Deck", StringComparison.OrdinalIgnoreCase))
                Problems.Add("name must not be Deck, so nobody takes the app for Deck itself.");
            return name;
        }

        private AppKind? Refuse(string problem)
        {
            Problems.Add(problem);
            return null;
        }

        private string? Text(JsonElement from, string name, string shownAs, int longest, bool required = true)
        {
            if (!from.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                if (required)
                    Problems.Add($"{shownAs} is missing.");
                return null;
            }

            var text = value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
            if (text.Length > 0 && text.Length <= longest && !text.Any(IsInvisible))
                return text;
            Problems.Add($"{shownAs} must be text of 1 to {longest} characters, with no invisible ones.");
            return null;
        }

        /// <summary>These could make one name look like another.</summary>
        private static bool IsInvisible(char c) => char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

        private string? FilePath(JsonElement root, string name, bool required, string[] endings)
        {
            if (Text(root, name, name, 200, required) is not { } path)
                return null;
            if (!AppPackage.IsSafePath(path))
                Problems.Add($"{name} must be a file inside the app's folder, such as assets/file.png.");
            else if (endings.Length > 0 && !endings.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                Problems.Add($"{name} must end in {string.Join(" or ", endings)}.");
            return path;
        }

        private IReadOnlyList<JsonElement> List(JsonElement root, string name, int most)
        {
            if (!root.TryGetProperty(name, out var list) || list.ValueKind == JsonValueKind.Null)
                return [];
            if (list.ValueKind == JsonValueKind.Array && list.GetArrayLength() <= most)
                return [.. list.EnumerateArray()];
            Problems.Add($"{name} must be a list in [ ] with at most {most} items.");
            return [];
        }

        private IReadOnlyList<string> Words(JsonElement root, string name, Func<string, bool> accept, string problem)
        {
            var items = List(root, name, 50);
            if (items.All(i => i.ValueKind == JsonValueKind.String && accept(i.GetString()!)))
                return [.. items.Select(i => i.GetString()!).Distinct()];
            Problems.Add(problem);
            return [];
        }

        private List<AppAction> Actions(JsonElement root)
        {
            List<AppAction> actions = [];
            foreach (var (item, where) in Objects(root, "actions", 20))
            {
                var id = Key(item, "id", where, actions.Select(a => a.Id));
                var label = Text(item, "label", $"{where} label", 60);
                if (id is not null && label is not null)
                    actions.Add(new(id, label));
            }

            return actions;
        }

        private List<SettingDefinition> Settings(JsonElement root)
        {
            List<SettingDefinition> settings = [];
            foreach (var (item, where) in Objects(root, "settings", 50))
            {
                var key = Key(item, "key", where, settings.Select(s => s.Key));
                var label = Text(item, "label", $"{where} label", 100);
                if (Text(item, "type", $"{where} type", 20) is not { } typeName)
                    continue;
                if (!typeName.All(char.IsAsciiLetterLower) || !Enum.TryParse<SettingType>(typeName, ignoreCase: true, out var type))
                {
                    Problems.Add($"{where} type must be one of {string.Join(", ", Enum.GetNames<SettingType>()).ToLowerInvariant()}.");
                    continue;
                }

                if (Setting(item, where, key ?? "", label ?? "", type) is { } setting && key is not null && label is not null)
                    settings.Add(setting);
            }

            return settings;
        }

        private SettingDefinition? Setting(JsonElement item, string where, string key, string label, SettingType type)
        {
            var before = Problems.Count;
            var (min, max) = (Limit(item, "min", where), Limit(item, "max", where));
            if (min > max)
                Problems.Add($"{where} min is larger than max.");

            string[]? choices = null;
            if (type == SettingType.Choice)
            {
                choices = item.TryGetProperty("choices", out var list) && list.ValueKind == JsonValueKind.Array
                    ? [.. list.EnumerateArray().Select(c => c.ValueKind == JsonValueKind.String ? c.GetString()! : "")]
                    : [];
                if (choices.Length is 0 or > 100 || choices.Any(string.IsNullOrWhiteSpace))
                    Problems.Add($"{where} needs choices, a list of 1 to 100 texts.");
            }

            var hasLocal = item.TryGetProperty("local", out var local);
            if (hasLocal && local.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                Problems.Add($"{where} local must be true or false.");
            if (Problems.Count > before)
                return null;

            var hasDefault = item.TryGetProperty("default", out var given);
            if (hasDefault && type == SettingType.Secret)
            {
                Problems.Add($"{where} is a secret, so it cannot have a default.");
                return null;
            }

            var setting = new SettingDefinition(key, label, type, hasDefault ? given.Clone() : type switch
            {
                SettingType.Number => SettingDefinition.Json(Math.Clamp(0, min ?? double.MinValue, max ?? double.MaxValue)),
                SettingType.Toggle => SettingDefinition.Json(false),
                SettingType.Choice => SettingDefinition.Json(choices![0]),
                SettingType.Colour => SettingDefinition.Json(AppearanceSettings.DefaultAccent),
                _ => SettingDefinition.Json(""),
            }, min, max, choices, type == SettingType.Secret || (hasLocal && local.GetBoolean()));

            if (setting.Check(setting.Default) is not { } problem)
                return setting;
            Problems.Add($"{where} default is not allowed. {problem}");
            return null;
        }

        private double? Limit(JsonElement item, string name, string where)
        {
            if (!item.TryGetProperty(name, out var value))
                return null;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number))
                return number;
            Problems.Add($"{where} {name} must be a number.");
            return null;
        }

        private string? Key(JsonElement item, string name, string where, IEnumerable<string> taken)
        {
            if (Text(item, name, $"{where} {name}", 64) is not { } key)
                return null;
            if (!SafeKey().IsMatch(key))
                Problems.Add($"{where} {name} must start with a letter and use only letters, digits, hyphens and underscores.");
            else if (taken.Contains(key, StringComparer.OrdinalIgnoreCase))
                Problems.Add($"{where} {name} '{key}' is used twice.");
            else
                return key;
            return null;
        }

        private IEnumerable<(JsonElement Item, string Where)> Objects(JsonElement root, string name, int most)
        {
            var index = 0;
            foreach (var item in List(root, name, most))
            {
                var where = $"{name} item {++index}";
                if (item.ValueKind == JsonValueKind.Object)
                    yield return (item, where);
                else
                    Problems.Add($"{where} must be an object in {{ }}.");
            }
        }
    }

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_-]*\z")]
    private static partial Regex SafeKey();

    /// <summary>The last part must be letters, which rules out addresses such as 127.0.0.1.</summary>
    [GeneratedRegex(@"\A([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+([a-z]{2,63}|xn--[a-z0-9-]{1,59})\z")]
    private static partial Regex HostName();
}

using System.Text.Json.Nodes;
using Deck.Core.Apps;

namespace Deck.Core.Tests.Apps;

public class AppManifestTests
{
    internal const string Timer = """
        {
          "manifestVersion": 1, "id": "com.example.timer", "name": "Timer", "version": "1.0.0", "author": "Example",
          "icon": "icon.png", "type": "panel", "entry": "index.html",
          "permissions": ["storage", "notifications"], "network": [],
          "actions": [ { "id": "start", "label": "Start timer" } ],
          "settings": [
            { "key": "minutes", "label": "Length (minutes)", "type": "number", "default": 25, "min": 1 },
            { "key": "sound", "label": "Play a sound", "type": "toggle", "default": true }
          ]
        }
        """;

    private static IReadOnlyList<string> ProblemsWith(Action<JsonObject> change)
    {
        var json = JsonNode.Parse(Timer)!.AsObject();
        change(json);
        Assert.Null(AppManifest.Parse(json.ToJsonString(), out var problems));
        return problems;
    }

    [Fact]
    public void The_example_in_the_design_is_read_exactly()
    {
        var app = AppManifest.Parse(Timer, out var problems);
        Assert.Empty(problems);
        Assert.Equal(("com.example.timer", "Timer", "1.0.0", "Example", AppKind.Panel, "index.html", "icon.png"),
            (app!.Id, app.Name, app.Version, app.Author, app.Kind, app.Entry, app.Icon));
        Assert.Equal(["storage", "notifications"], app.Permissions);
        Assert.Equal([new AppAction("start", "Start timer")], app.Actions);
        Assert.Equal(("minutes", SettingType.Number, 25d, 1d), (app.Settings[0].Key, app.Settings[0].Type, app.Settings[0].Default.GetDouble(), app.Settings[0].Min));
        Assert.True(app.Settings[1].Default.GetBoolean());
    }

    [Fact]
    public void Only_the_essentials_are_required()
    {
        var app = AppManifest.Parse("""{ "manifestVersion": 1, "id": "a", "name": "A", "version": "1", "type": "window", "entry": "bin/a.exe" }""", out var problems);
        Assert.Empty(problems);
        Assert.Equal((AppKind.Window, "bin/a.exe", null), (app!.Kind, app.Entry, app.Icon));
        Assert.Empty(app.Permissions);
    }

    [Theory]
    [InlineData("id", "\"Bad Id\"")]
    [InlineData("id", "\"..\"")]
    [InlineData("name", "\"\"")]
    [InlineData("name", "5")]
    [InlineData("name", "\"deck\"")]
    [InlineData("name", "\"De\\u200bck\"")]
    [InlineData("author", "\"\\u202eevil\"")]
    [InlineData("version", "null")]
    [InlineData("type", "\"builtin\"")]
    [InlineData("type", "\"service\"")]
    [InlineData("manifestVersion", "2")]
    [InlineData("entry", "\"../other/index.html\"")]
    [InlineData("entry", "\"C:/Windows/index.html\"")]
    [InlineData("entry", "\"/index.html\"")]
    [InlineData("entry", "\"a\\\\..\\\\..\\\\index.html\"")]
    [InlineData("entry", "\"run.exe\"")]
    [InlineData("icon", "\"../icon.png\"")]
    [InlineData("icon", "\"icon.svg\"")]
    [InlineData("permissions", "[\"camera\"]")]
    [InlineData("permissions", "\"storage\"")]
    [InlineData("network", "[\"*\"]")]
    [InlineData("network", "[\"*.example.com\"]")]
    [InlineData("network", "[\"https://example.com\"]")]
    [InlineData("network", "[\"example.com; script-src *\"]")]
    [InlineData("network", "[\"localhost\"]")]
    [InlineData("network", "[\"127.0.0.1\"]")]
    [InlineData("actions", "[{ \"id\": \"start\" }]")]
    [InlineData("actions", "[{ \"id\": \"a b\", \"label\": \"x\" }]")]
    [InlineData("settings", "[{ \"key\": \"k\", \"label\": \"L\", \"type\": \"magic\" }]")]
    [InlineData("settings", "[{ \"key\": \"k\", \"label\": \"L\", \"type\": \"number\", \"min\": 5, \"default\": 1 }]")]
    [InlineData("settings", "[{ \"key\": \"k\", \"label\": \"L\", \"type\": \"number\", \"min\": 5, \"max\": 1 }]")]
    [InlineData("settings", "[{ \"key\": \"k\", \"label\": \"L\", \"type\": \"choice\" }]")]
    [InlineData("settings", "[{ \"key\": \"k\", \"label\": \"L\", \"type\": \"text\" }, { \"key\": \"k\", \"label\": \"M\", \"type\": \"text\" }]")]
    [InlineData("settings", "[{ \"key\": \"k\", \"label\": \"L\", \"type\": \"secret\", \"default\": \"hunter2\" }]")]
    public void Each_mistake_names_its_field(string field, string value)
    {
        var problems = ProblemsWith(json => json[field] = JsonNode.Parse(value));
        Assert.Contains(field, Assert.Single(problems));
    }

    [Fact]
    public void Description_lists_everything_to_agree_to()
    {
        var app = AppManifest.Parse(Timer.Replace("\"network\": []", "\"network\": [\"api.example.com\"]"), out _)!;
        var described = app.Describe("C:/apps/timer");
        Assert.Equal(["storage", "notifications", "host:api.example.com"], described.Asks);
        Assert.Equal(Path.Combine("C:/apps/timer", "icon.png"), described.IconFile);
        Assert.Equal(("com.example.timer", "Timer", AppKind.Panel, 2), (described.Id, described.Name, described.Kind, described.Settings.Count));
        Assert.Contains("program", (app with { Kind = AppKind.Window }).Describe("x").Asks);
        Assert.Null((app with { Icon = null }).Describe("x").IconFile);
    }

    [Fact]
    public void A_module_names_a_dll()
    {
        var app = AppManifest.Parse("""{ "manifestVersion": 1, "id": "a", "name": "A", "version": "1", "type": "module", "entry": "A.dll" }""", out var problems);
        Assert.Empty(problems);
        Assert.Equal(AppKind.Module, app!.Kind);
        Assert.Equal("module", app.Describe("x").Asks[0]);
        Assert.Equal(["Run inside Deck, with no limits"], AppAsk.Describe(app.Describe("x")));
    }

    [Fact]
    public void A_module_entry_must_be_a_dll() =>
        Assert.Equal(["entry must end in .dll."], ProblemsWith(json => { json["type"] = "module"; json["entry"] = "x.exe"; }));

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        var problems = ProblemsWith(json => { json["id"] = "NO"; json.Remove("name"); json["permissions"] = new JsonArray("camera"); });
        Assert.Equal(3, problems.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{ \"id\": ")]
    public void Text_that_is_not_a_manifest_is_explained(string json)
    {
        Assert.Null(AppManifest.Parse(json, out var problems));
        Assert.StartsWith("deck.json", Assert.Single(problems));
    }

    [Theory]
    [InlineData("text", "\"\"")]
    [InlineData("toggle", "false")]
    [InlineData("choice", "\"One\"")]
    [InlineData("secret", "\"\"")]
    [InlineData("number", "3")]
    public void Missing_default_gets_a_sensible_one(string type, string expected)
    {
        var json = JsonNode.Parse(Timer)!.AsObject();
        json["settings"] = JsonNode.Parse($$"""[{ "key": "k", "label": "L", "type": "{{type}}", "min": 3, "choices": ["One", "Two"] }]""");
        var app = AppManifest.Parse(json.ToJsonString(), out var problems);
        Assert.Empty(problems);
        Assert.Equal(expected, app!.Settings[0].Default.GetRawText());
    }
}

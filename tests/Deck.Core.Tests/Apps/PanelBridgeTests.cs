using System.Text.Json;
using System.Text.Json.Nodes;
using Deck.Core.Apps;
using Deck.Core.Storage;

namespace Deck.Core.Tests.Apps;

public sealed class PanelBridgeTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly ManualClock clock = new();
    private readonly FakeHost host = new();
    private readonly FakeSecrets secrets = new();
    private readonly AppSettings settings;
    private readonly JsonFileStore store;
    private readonly AppManifest app;

    private sealed class FakeHost : IPanelHost
    {
        public List<string> Notices { get; } = [];
        public List<string> Links { get; } = [];
        public IReadOnlyDictionary<string, string> Theme { get; } = new Dictionary<string, string> { ["mode"] = "dark", ["accent"] = "#112233" };
        public void Notify(string title, string text) => Notices.Add($"{title}|{text}");

        public string? OpenLink(string address)
        {
            Links.Add(address);
            return null;
        }
    }

    public PanelBridgeTests()
    {
        app = AppManifest.Parse("""
            { "manifestVersion": 1, "id": "a", "name": "A", "version": "1", "type": "panel", "entry": "a.html",
              "permissions": ["storage", "notifications", "links"],
              "settings": [ { "key": "minutes", "label": "M", "type": "number", "default": 25 },
                            { "key": "token", "label": "T", "type": "secret" } ] }
            """, out _)!;
        store = new(folder.Path, clock);
        settings = new(app.Describe(folder.Path), store, new(folder["local"], clock), secrets);
    }

    public void Dispose() => folder.Dispose();

    private JsonNode Call(string method, params object?[] args) => Ask(app, method, args);

    private JsonNode Ask(AppManifest who, string method, params object?[] args) =>
        JsonNode.Parse(new PanelBridge(who, settings, store, host, clock).Handle(JsonSerializer.Serialize(new { id = 7, method, args })))!;

    private static string? Error(JsonNode reply) => (string?)reply["error"];

    [Fact]
    public void Saved_data_comes_back_and_is_synced_with_the_app()
    {
        Assert.Null(Call("storage.get", "list")["value"]);
        var reply = Call("storage.set", "list", new[] { 1, 2 });
        Assert.Equal((7, null), ((int)reply["id"]!, Error(reply)));
        Assert.Equal("[1,2]", Call("storage.get", "list")["value"]!.ToJsonString());
        Assert.Equal("[\"list\"]", Call("storage.keys")["value"]!.ToJsonString());
        Assert.True(folder.Has("apps/a/data.json"));
        Call("storage.remove", "list");
        Assert.Null(Call("storage.get", "list")["value"]);
    }

    [Fact]
    public void Data_over_the_limit_is_refused_and_the_rest_kept()
    {
        Call("storage.set", "a", "keep");
        Assert.Contains("1 MB", Error(Call("storage.set", "b", new string('x', PanelBridge.MaxDataBytes))));
        Assert.Equal("keep", (string?)Call("storage.get", "a")["value"]);
        Assert.Null(Call("storage.get", "b")["value"]);
    }

    [Theory]
    [InlineData("storage.get", "storage")]
    [InlineData("storage.set", "storage")]
    [InlineData("storage.keys", "storage")]
    [InlineData("storage.remove", "storage")]
    [InlineData("notify", "notifications")]
    [InlineData("openLink", "links")]
    public void Call_without_its_permission_is_refused_by_name(string method, string permission)
    {
        var bare = app with { Permissions = [.. app.Permissions.Where(p => p != permission)] };
        Assert.Contains($"\"{permission}\"", Error(Ask(bare, method, "https://example.com", "x")));
        Assert.Empty(host.Notices);
        Assert.Empty(host.Links);
        Assert.False(folder.Has("apps/a/data.json"));
    }

    [Fact]
    public void Settings_are_read_but_secrets_only_when_asked_for_by_name()
    {
        settings.TrySetSecret("token", "hush", out _);
        Assert.Equal("""{"minutes":25}""", Call("settings.all")["value"]!.ToJsonString());
        Assert.Equal(25, (int)Call("settings.get", "minutes")["value"]!);
        Assert.NotNull(Error(Call("settings.get", "token")));
        Assert.NotNull(Error(Call("settings.get", "nope")));
        Assert.Equal("hush", (string?)Call("secrets.get", "token")["value"]);
        Assert.NotNull(Error(Call("secrets.get", "minutes")));
    }

    [Fact]
    public void Notices_name_the_app()
    {
        Call("notify", "Done", "Take a break");
        Assert.Equal(["A: Done|Take a break"], host.Notices);
        Assert.NotNull(Error(Call("notify", "", "")));
    }

    [Fact]
    public void Notices_are_limited_to_ten_a_minute()
    {
        var bridge = new PanelBridge(app, settings, store, host, clock);
        void Send() => bridge.Handle("""{ "id": 1, "method": "notify", "args": ["x", "y"] }""");
        for (var i = 0; i < 12; i++)
            Send();
        Assert.Equal(10, host.Notices.Count);
        clock.Now += TimeSpan.FromSeconds(61);
        Send();
        Assert.Equal(11, host.Notices.Count);
    }

    [Theory]
    [InlineData("https://example.com/", true)]
    [InlineData("http://example.com/", true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("C:\\Windows\\System32\\calc.exe", false)]
    [InlineData("ms-settings:", false)]
    [InlineData("javascript:alert(1)", false)]
    public void Only_web_links_open(string address, bool opens)
    {
        Assert.Equal(opens, Error(Call("openLink", address)) is null);
        Assert.Equal(opens ? 1 : 0, host.Links.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{ "id": 1, "method": "format.disk", "args": [] }""")]
    [InlineData("""{ "id": 1, "method": "storage.get", "args": [] }""")]
    [InlineData("""{ "id": 1, "method": "storage.set", "args": [5, 5] }""")]
    [InlineData("""{ "id": 1, "method": "storage.get", "args": "x" }""")]
    public void Nonsense_gets_an_error_and_never_throws(string message) =>
        Assert.NotNull(Error(JsonNode.Parse(new PanelBridge(app, settings, store, host, clock).Handle(message))!));

    [Fact]
    public void Page_is_told_about_changes()
    {
        var bridge = new PanelBridge(app, settings, store, host, clock);
        Assert.Equal("""{"event":"action","data":"start"}""", PanelBridge.Action("start"));
        Assert.Equal("""{"event":"setting","data":{"key":"minutes","value":25}}""", bridge.SettingChanged("minutes"));
        Assert.Equal("""{"event":"setting","data":{"key":"token","value":null}}""", bridge.SettingChanged("token"));
        Assert.Equal("""{"event":"theme","data":{"mode":"dark","accent":"#112233"}}""", bridge.ThemeChanged());
        Assert.Equal("dark", (string?)Call("theme")["value"]!["mode"]);
    }
}

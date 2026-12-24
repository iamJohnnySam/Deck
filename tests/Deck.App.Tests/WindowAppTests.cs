using System.Diagnostics;
using System.Text.Json.Nodes;
using Deck.App.Apps;
using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class WindowAppTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly FakeSecrets secrets = new();
    private readonly InstalledApp installed;
    private readonly WindowApp app;
    private readonly AppSettings settings;

    public WindowAppTests()
    {
        var manifest = AppManifest.Parse("""
            { "manifestVersion": 1, "id": "hello", "name": "Hello", "version": "1", "type": "window", "entry": "bin/run.cmd",
              "actions": [ { "id": "wave", "label": "Wave" } ],
              "settings": [ { "key": "who", "label": "Who", "type": "text", "default": "you" }, { "key": "token", "label": "T", "type": "secret" } ] }
            """, out _)!;
        folder.Write("app/bin/run.cmd", "@echo off\r\n(echo %CD%\r\necho %*\r\nset DECK_)> \"%DECK_DATA_FOLDER%\\out.tmp\"\r\nmove /y \"%DECK_DATA_FOLDER%\\out.tmp\" \"%DECK_DATA_FOLDER%\\out.txt\" >nul\r\n");
        installed = new(manifest, folder["app"]);
        app = new(installed, new(folder["data dir"], folder["live"], "Deck test", () => ("dark", "#112233")));
        var store = new JsonFileStore(folder["data"], new ManualClock());
        settings = new(app.Descriptor, store, store, secrets);
    }

    public void Dispose()
    {
        // The script may take a moment to finish and let go of its folder.
        SpinWait.SpinUntil(() =>
        {
            try
            {
                if (Directory.Exists(folder["app"]))
                    Directory.Delete(folder["app"], recursive: true);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }, 5000);
        folder.Dispose();
    }

    private string[] Output()
    {
        var file = folder["data dir/apps/hello/files/out.txt"];
        string[]? lines = null;

        // The script may still hold the file for a moment after it appears.
        var ran = SpinWait.SpinUntil(() =>
        {
            try
            {
                lines = File.ReadAllLines(file);
                File.Delete(file);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }, 5000);
        Assert.True(ran, "The app did not run.");
        return lines!;
    }

    private JsonNode Live() => JsonNode.Parse(folder.Read("live/hello.json"))!;

    [Fact]
    public void Program_starts_in_its_folder_with_what_it_needs()
    {
        settings.TrySetSecret("token", "hush", out _);
        Assert.Null(app.Launch(settings, null));
        var lines = Output();
        Assert.Equal(Path.GetFullPath(folder["app"]), lines[0], ignoreCase: true);
        Assert.Contains("DECK_APP_ID=hello", lines);
        Assert.Contains("DECK_THEME=dark", lines);
        Assert.Contains("DECK_ACCENT=#112233", lines);
        Assert.Contains("DECK_SECRETS=Deck test", lines);
        Assert.Contains($"DECK_DATA_FOLDER={Path.GetFullPath(folder["data dir/apps/hello/files"])}", lines);
        Assert.Contains($"DECK_SETTINGS_FILE={Path.GetFullPath(folder["live/hello.json"])}", lines);
        Assert.Contains(lines, l => l.StartsWith("DECK_EXE=", StringComparison.Ordinal));
        Assert.DoesNotContain("hush", string.Join("", lines) + folder.Read("live/hello.json"));
        Assert.Equal("""{"who":"you"}""", Live().ToJsonString());
    }

    [Fact]
    public void Action_is_passed_on()
    {
        Assert.Null(app.Launch(settings, "wave"));
        Assert.Equal("--deck-action wave", Output()[1].Trim());
    }

    [Fact]
    public void Settings_file_follows_changes_after_a_start()
    {
        app.Launch(settings, null);
        Output();
        settings.TrySet("who", SettingDefinition.Json("everyone"), out _);
        Assert.Equal("everyone", (string?)Live()["who"]);
    }

    [Fact]
    public void Deleted_settings_file_is_not_written_again_by_a_later_change()
    {
        app.Launch(settings, null);
        Output();
        File.Delete(folder["live/hello.json"]);
        settings.TrySet("who", SettingDefinition.Json("everyone"), out _);
        Assert.False(folder.Has("live/hello.json"));
    }

    [Fact]
    public void Program_that_cannot_start_is_explained()
    {
        File.Delete(folder["app/bin/run.cmd"]);
        Assert.StartsWith("Hello could not start", app.Launch(settings, null));
    }

    [Fact]
    public void Children_of_a_program_are_found()
    {
        using var parent = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 6 127.0.0.1 >nul") { CreateNoWindow = true })!;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => ProcessTree.WithChildren(parent.Id).Count > 1, 4000));
            Assert.Equal(parent.Id, ProcessTree.WithChildren(parent.Id)[0]);
        }
        finally
        {
            parent.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public void Secret_is_given_to_an_app_that_deck_started()
    {
        secrets.Set("hello", "token", "hush");
        List<string> prefixes = [];
        (int, string) Ask(string? key, string? id, string? prefix)
        {
            var output = new StringWriter();
            return (SecretCommand.Run(key, id, prefix, p => { prefixes.Add(p); return secrets; }, output), output.ToString());
        }

        Assert.Equal((0, "hush"), Ask("token", "hello", "Deck test"));
        Assert.Equal(["Deck test"], prefixes);
        Assert.Equal((1, ""), Ask("other", "hello", "Deck test"));
        Assert.Equal((1, ""), Ask("token", null, "Deck test"));
        Assert.Equal((1, ""), Ask("token", "hello", null));
        Assert.Equal((1, ""), Ask(null, "hello", "Deck test"));
    }
}

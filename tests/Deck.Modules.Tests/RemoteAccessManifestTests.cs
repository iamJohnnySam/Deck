using Deck.Core.Apps;

namespace Deck.Modules.Tests;

public class RemoteAccessManifestTests
{
    [Fact]
    public void Remote_access_declares_its_settings()
    {
        var app = ModuleDescriptor.Of("remote-access");

        Assert.Equal(["accept", "name", "passphrase", "github-token", "repository", "turn-url", "turn-username", "turn-password", "shared", "allow-push"],
            app.Settings.Select(s => s.Key));
        Assert.Equal(["passphrase", "github-token", "turn-password"], app.Settings.Where(s => s.Type == SettingType.Secret).Select(s => s.Key));
        Assert.False(app.Settings.Single(s => s.Key == "accept").Default.GetBoolean());
        Assert.False(app.Settings.Single(s => s.Key == "allow-push").Default.GetBoolean());
        Assert.All(app.Settings.Where(s => s.Key is "accept" or "name" or "shared" or "allow-push"), s => Assert.True(s.Local));
    }
}

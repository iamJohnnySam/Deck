using Deck.Core.Storage;

namespace Deck.Core.Apps;

/// <summary>Hands out one shared <see cref="AppSettings"/> per app, so its panel and settings window agree.</summary>
public sealed class AppSettingsRegistry(JsonFileStore synced, JsonFileStore local)
{
    private readonly Dictionary<string, AppSettings> settings = [];

    public AppSettings For(AppDescriptor app)
    {
        if (!settings.TryGetValue(app.Id, out var value))
            settings[app.Id] = value = new(app, synced, local);
        return value;
    }

    /// <summary>Reloads the apps whose files a sync has replaced.</summary>
    public void Reload(IEnumerable<string> updatedFiles)
    {
        foreach (var file in updatedFiles)
        {
            if (file.Split('/') is ["apps", var id, "settings.json"] && settings.TryGetValue(id, out var value))
                value.Reload();
        }
    }
}

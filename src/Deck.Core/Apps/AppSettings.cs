using System.Text.Json;
using Deck.Core.Storage;

namespace Deck.Core.Apps;

/// <summary>One app's settings, in files of its own.</summary>
public sealed class AppSettings
{
    private readonly AppDescriptor app;
    private readonly JsonFileStore synced;
    private readonly JsonFileStore local;
    private Dictionary<string, JsonElement> syncedValues = [];
    private Dictionary<string, JsonElement> localValues = [];

    public AppSettings(AppDescriptor app, JsonFileStore synced, JsonFileStore local)
    {
        if (!AppDescriptor.IsValidId(app.Id))
            throw new ArgumentException($"'{app.Id}' is not a valid app id.", nameof(app));
        (this.app, this.synced, this.local) = (app, synced, local);
        Load();
    }

    private string SyncedFile => $"apps/{app.Id}/settings.json";
    private string LocalFile => $"{app.Id}.json";

    /// <summary>Raised with the key that changed.</summary>
    public event Action<string>? Changed;

    /// <summary>Set when a file could not be read and defaults were used instead.</summary>
    public string? DamagedCopyPath { get; private set; }

    public T Get<T>(string key)
    {
        var definition = Find(key) ?? throw new ArgumentException($"{app.Id} has no setting '{key}'.", nameof(key));
        var values = definition.Local ? localValues : syncedValues;
        if (values.TryGetValue(key, out var value) && definition.Check(value) is null)
        {
            try
            {
                return value.Deserialize<T>()!;
            }
            catch (JsonException)
            {
            }
        }

        return definition.Default.Deserialize<T>()!;
    }

    public bool TrySet(string key, JsonElement value, out string? error)
    {
        var definition = Find(key);
        error = definition is null ? "This app has no such setting." : definition.Check(value);
        if (error is not null)
            return false;

        var isLocal = definition!.Local;
        var next = new Dictionary<string, JsonElement>(isLocal ? localValues : syncedValues) { [key] = value.Clone() };
        if (isLocal)
        {
            local.Save(LocalFile, next);
            localValues = next;
        }
        else
        {
            synced.Save(SyncedFile, next);
            syncedValues = next;
        }

        Changed?.Invoke(key);
        return true;
    }

    public void Reset()
    {
        synced.Save(SyncedFile, new Dictionary<string, JsonElement>());
        local.Save(LocalFile, new Dictionary<string, JsonElement>());
        (syncedValues, localValues) = ([], []);
        RaiseAllChanged();
    }

    /// <summary>Reads the files again, for example after a sync.</summary>
    public void Reload()
    {
        Load();
        RaiseAllChanged();
    }

    private void Load()
    {
        var fromSynced = synced.Load<Dictionary<string, JsonElement>>(SyncedFile);
        var fromLocal = local.Load<Dictionary<string, JsonElement>>(LocalFile);
        (syncedValues, localValues) = (fromSynced.Value, fromLocal.Value);
        DamagedCopyPath = fromSynced.DamagedCopyPath ?? fromLocal.DamagedCopyPath ?? DamagedCopyPath;
    }

    private void RaiseAllChanged()
    {
        foreach (var setting in app.Settings)
            Changed?.Invoke(setting.Key);
    }

    private SettingDefinition? Find(string key) => app.Settings.FirstOrDefault(s => s.Key == key);
}

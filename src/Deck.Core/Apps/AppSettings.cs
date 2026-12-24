using System.Text;
using System.Text.Json;
using Deck.Core.Storage;

namespace Deck.Core.Apps;

/// <summary>One app's settings, in files of its own.</summary>
public sealed class AppSettings
{
    /// <summary>The most that Windows Credential Manager accepts.</summary>
    private const int MaxSecretBytes = 2560;

    private readonly AppDescriptor app;
    private readonly JsonFileStore synced;
    private readonly JsonFileStore local;
    private readonly ISecretStore? secrets;
    private Dictionary<string, JsonElement> syncedValues = [];
    private Dictionary<string, JsonElement> localValues = [];

    public AppSettings(AppDescriptor app, JsonFileStore synced, JsonFileStore local, ISecretStore? secrets = null)
    {
        if (!AppDescriptor.IsValidId(app.Id))
            throw new ArgumentException($"'{app.Id}' is not a valid app id.", nameof(app));
        (this.app, this.synced, this.local, this.secrets) = (app, synced, local, secrets);
        Load();
    }

    /// <summary>The version of the app these settings belong to.</summary>
    internal AppDescriptor App => app;

    private string SyncedFile => $"apps/{app.Id}/settings.json";
    private string LocalFile => $"{app.Id}.json";

    /// <summary>Raised with the key that changed.</summary>
    public event Action<string>? Changed;

    /// <summary>Set when a file could not be read and defaults were used instead.</summary>
    public string? DamagedCopyPath { get; private set; }

    public T Get<T>(string key)
    {
        var definition = Find(key);
        if (definition is null or { Type: SettingType.Secret })
            throw new ArgumentException($"{app.Id} has no readable setting '{key}'.", nameof(key));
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
        error = definition switch
        {
            null => "This app has no such setting.",
            { Type: SettingType.Secret } => "A secret cannot be saved in a settings file.",
            _ => definition.Check(value),
        };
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

    public string? GetSecret(string key)
    {
        RequireSecret(key);
        return secrets?.Get(app.Id, key);
    }

    /// <summary>An empty value deletes the secret.</summary>
    public bool TrySetSecret(string key, string value, out string? error)
    {
        RequireSecret(key);
        error = secrets is null ? "Secrets cannot be saved here."
            : Encoding.UTF8.GetByteCount(value) > MaxSecretBytes ? "This is too long for Windows to keep."
            : null;
        if (error is not null)
            return false;

        if (value.Length == 0)
            secrets!.Delete(app.Id, key);
        else
            secrets!.Set(app.Id, key, value);
        Changed?.Invoke(key);
        return true;
    }

    public void Reset()
    {
        synced.Save(SyncedFile, new Dictionary<string, JsonElement>());
        local.Save(LocalFile, new Dictionary<string, JsonElement>());
        (syncedValues, localValues) = ([], []);
        DeleteSecrets();
        RaiseAllChanged();
    }

    public void DeleteSecrets()
    {
        foreach (var secret in app.Settings.Where(s => s.Type == SettingType.Secret))
            secrets?.Delete(app.Id, secret.Key);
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

    private void RequireSecret(string key)
    {
        if (Find(key) is not { Type: SettingType.Secret })
            throw new ArgumentException($"{app.Id} has no secret '{key}'.", nameof(key));
    }

    private SettingDefinition? Find(string key) => app.Settings.FirstOrDefault(s => s.Key == key);
}

using Deck.Core.Storage;

namespace Deck.Core.Settings;

/// <summary>The current value of one settings file, saved whenever it changes.</summary>
public sealed class LiveSettings<T> where T : class, new()
{
    private readonly JsonFileStore store;
    private readonly string file;

    public LiveSettings(JsonFileStore store, string file)
    {
        this.store = store;
        this.file = file;
        (Current, DamagedCopyPath) = store.Load<T>(file);
    }

    public T Current { get; private set; }

    /// <summary>Set when the file could not be read and defaults were used instead.</summary>
    public string? DamagedCopyPath { get; private set; }

    public event Action? Changed;

    public void Update(Func<T, T> change)
    {
        var next = change(Current);
        store.Save(file, next);
        Current = next;
        Changed?.Invoke();
    }

    public void Reload()
    {
        (Current, var damaged) = store.Load<T>(file);
        DamagedCopyPath = damaged ?? DamagedCopyPath;
        Changed?.Invoke();
    }
}

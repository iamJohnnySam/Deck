using Deck.Core.Settings;

namespace Deck.Core.Apps;

/// <summary>Every app Deck knows about, and which of them are on the toolbar.</summary>
public sealed class AppCatalog(IEnumerable<IDeckApp> apps, LiveSettings<MachineSettings> machine)
{
    public event Action? Changed;

    public IReadOnlyList<IDeckApp> All { get; } = [.. apps];

    public IReadOnlyList<IDeckApp> Visible =>
        [.. All.Where(a => StateOf(a.Descriptor.Id) is { Enabled: true, Hidden: false }).OrderBy(a => StateOf(a.Descriptor.Id).Order)];

    public AppState StateOf(string id) => machine.Current.Apps.GetValueOrDefault(id) ?? new();

    public void Update(string id, Func<AppState, AppState> change)
    {
        machine.Update(m => m with { Apps = new(m.Apps) { [id] = change(StateOf(id)) } });
        Changed?.Invoke();
    }

    public void SetEnabled(string id, bool on) => Update(id, s => s with { Enabled = on });

    public void SetHidden(string id, bool hidden) => Update(id, s => s with { Hidden = hidden });
}

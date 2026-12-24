using Deck.Core.Settings;

namespace Deck.Core.Apps;

/// <summary>Every app Deck knows about, and which of them are on the toolbar.</summary>
public sealed class AppCatalog(IEnumerable<IDeckApp> apps, LiveSettings<MachineSettings> machine)
{
    private IReadOnlyList<IDeckApp> all = [.. apps];

    public event Action? Changed;

    public IReadOnlyList<IDeckApp> All => all;

    public IReadOnlyList<IDeckApp> Visible =>
        [.. all.Where(a => IsOn(a.Descriptor.Id) && !StateOf(a.Descriptor.Id).Hidden).OrderBy(a => StateOf(a.Descriptor.Id).Order)];

    public AppState StateOf(string id) => machine.Current.Apps.GetValueOrDefault(id) ?? new();

    /// <summary>Adds an app, or replaces the one with the same id.</summary>
    public void Put(IDeckApp app)
    {
        var id = app.Descriptor.Id;
        RefuseBuiltIn(id);
        all = Find(id) is { } old ? [.. all.Select(a => a == old ? app : a)] : [.. all, app];
        Changed?.Invoke();
    }

    /// <summary>Takes an added app out, along with what the user agreed to.</summary>
    public void Remove(string id)
    {
        RefuseBuiltIn(id);
        all = [.. all.Where(a => a.Descriptor.Id != id)];
        machine.Update(m => m with { Apps = new(m.Apps.Where(a => a.Key != id)) });
        Changed?.Invoke();
    }

    /// <summary>True when an added app asks for something the user has not agreed to.</summary>
    public bool NeedsApproval(string id) =>
        Find(id)?.Descriptor is { Kind: not AppKind.BuiltIn } app
        && (StateOf(id).Approved is not { } approved || app.Asks.Except(approved).Any());

    public bool IsOn(string id) => StateOf(id).Enabled && !NeedsApproval(id);

    /// <summary>Records that the user agreed to everything the app asks for, and turns it on.</summary>
    public void Approve(string id)
    {
        if (Find(id) is { } app)
            Update(id, s => s with { Enabled = true, Approved = [.. app.Descriptor.Asks] });
    }

    public void Update(string id, Func<AppState, AppState> change)
    {
        machine.Update(m => m with { Apps = new(m.Apps) { [id] = change(StateOf(id)) } });
        Changed?.Invoke();
    }

    public void SetEnabled(string id, bool on) => Update(id, s => s with { Enabled = on });

    public void SetHidden(string id, bool hidden) => Update(id, s => s with { Hidden = hidden });

    private IDeckApp? Find(string id) => all.FirstOrDefault(a => a.Descriptor.Id == id);

    private void RefuseBuiltIn(string id)
    {
        if (Find(id)?.Descriptor.Kind == AppKind.BuiltIn)
            throw new InvalidOperationException($"'{id}' is one of Deck's own tools.");
    }
}

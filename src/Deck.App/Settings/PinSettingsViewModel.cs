using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.Core.Pins;
using Deck.Core.Settings;

namespace Deck.App.Settings;

/// <summary>The settings window for one pinned item.</summary>
public sealed partial class PinSettingsViewModel : ObservableObject
{
    private readonly string id;
    private readonly LiveSettings<MachineSettings> machine;
    private string name;
    private string target;

    public PinSettingsViewModel(string id, LiveSettings<MachineSettings> machine)
    {
        (this.id, this.machine) = (id, machine);
        var pin = Current ?? throw new ArgumentException("This item is no longer pinned.", nameof(id));
        (name, target) = (pin.Name, pin.Target);
        Title = $"{pin.Name} settings";
    }

    public string Title { get; }

    public string Name
    {
        get => name;
        set
        {
            SetProperty(ref name, value);
            Error = string.IsNullOrWhiteSpace(value) ? "Enter a name." : null;
            if (Error is null)
                Update(p => p with { Name = value.Trim() });
        }
    }

    public string Target
    {
        get => target;
        set
        {
            SetProperty(ref target, value);
            if (PinList.TryCreate(value, out var pin, out var error))
                Update(p => p with { Target = pin!.Target, Kind = pin.Kind });
            Error = error;
        }
    }

    public string Arguments
    {
        get => Current?.Arguments ?? "";
        set => Update(p => p with { Arguments = string.IsNullOrWhiteSpace(value) ? null : value.Trim() });
    }

    public string? Icon
    {
        get => Current?.Icon;
        set
        {
            Update(p => p with { Icon = value });
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [RelayCommand]
    private void UseDefaultIcon() => Icon = null;

    private PinnedItem? Current => machine.Current.Pins.FirstOrDefault(p => p.Id == id);

    private void Update(Func<PinnedItem, PinnedItem> change) =>
        machine.Update(m => m with { Pins = [.. m.Pins.Select(p => p.Id == id ? change(p) : p)] });
}

using CommunityToolkit.Mvvm.ComponentModel;
using Deck.Core.Apps;
using Deck.Core.Live;

namespace Deck.App.Live;

public interface ISystemMeter
{
    ProcessorTimes Processor();

    /// <summary>In bytes.</summary>
    (ulong Used, ulong All) Memory();
}

/// <summary>How busy the processor and the memory are.</summary>
public sealed partial class SystemApp : ObservableObject, IDeckApp, ILiveApp
{
    private readonly ISystemMeter meter;
    private readonly AppSettings settings;
    private readonly Load load = new();

    public SystemApp(ISystemMeter meter, Func<AppDescriptor, AppSettings> settings)
    {
        (this.meter, this.settings) = (meter, settings(Description));
        this.settings.Changed += _ => Show();
    }

    public static AppDescriptor Description { get; } = new("system", "System", AppKind.BuiltIn, "\uE9D9", [],
        [new("show", "On the bar", SettingType.Choice, SettingDefinition.Json("Processor"), Choices: ["Processor", "Memory"])]);

    public AppDescriptor Descriptor => Description;

    [ObservableProperty]
    public partial string? Reading { get; private set; }

    [ObservableProperty]
    public partial string? Sign { get; private set; }

    [ObservableProperty]
    public partial string? InWords { get; private set; }

    [ObservableProperty]
    public partial string Processor { get; private set; } = "";

    [ObservableProperty]
    public partial string Memory { get; private set; } = "";

    [ObservableProperty]
    public partial string MemoryDetail { get; private set; } = "";

    [ObservableProperty]
    public partial double MemoryPart { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<double> History { get; private set; } = [];

    public object CreatePanel(AppSettings settings) => new SystemPanel { DataContext = this };

    public void Invoke(string actionId)
    {
    }

    /// <summary>Call once a second.</summary>
    public void Tick()
    {
        load.Add(meter.Processor());
        Show();
    }

    private void Show()
    {
        if (load.Now is not { } busy)
            return;
        const double giga = 1024 * 1024 * 1024;
        var (used, all) = meter.Memory();
        MemoryPart = all == 0 ? 0 : (double)used / all;
        (Processor, Memory) = ($"{busy * 100:0}%", $"{MemoryPart * 100:0}%");
        MemoryDetail = $"{used / giga:0.0} of {all / giga:0.0} GB in use";
        History = [.. load.History];
        (Reading, Sign) = settings.Get<string>("show") == "Memory" ? (Memory, "RAM") : (Processor, "CPU");
        InWords = $"processor {Processor}, memory {Memory}";
    }
}

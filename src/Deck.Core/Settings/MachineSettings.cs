using System.Text.Json;
using System.Text.Json.Serialization;
using Deck.Core.Edge;
using Deck.Core.Pins;

namespace Deck.Core.Settings;

public sealed record AppState
{
    public bool Enabled { get; init; } = true;
    public bool Hidden { get; init; }
    public int Order { get; init; }
    public string? Shortcut { get; init; }
    public string? Icon { get; init; }

    /// <summary>What the user has agreed that an added app may do, or null when they have not been asked.</summary>
    public List<string>? Approved { get; init; }
}

/// <summary>Choices that belong to this PC only. Unusable values are corrected as they are set.</summary>
public sealed record MachineSettings
{
    public const string DefaultToggleShortcut = "Ctrl+Alt+D";
    public const string DefaultStopShortcut = "Ctrl+Alt+S";

    public static string DefaultSaveFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Deck");

    public string SaveFolder { get; init => field = string.IsNullOrWhiteSpace(value) ? DefaultSaveFolder : value; } = DefaultSaveFolder;
    public Side Side { get; init; } = Side.Right;
    public int DwellMs { get; init => field = Math.Clamp(value, 50, 2000); } = 400;
    public int CloseDelayMs { get; init => field = Math.Clamp(value, 100, 5000); } = 400;
    public double ZoneStart { get; init => field = Math.Clamp(value, 0, 1); }
    public double ZoneEnd { get; init => field = Math.Clamp(value, 0, 1); } = 1;
    public List<string> DisabledMonitors { get; init => field = value ?? []; } = [];
    public string ToggleShortcut { get; init => field = value ?? DefaultToggleShortcut; } = DefaultToggleShortcut;
    /// <summary>Stops the auto clicker and the mouse mover.</summary>
    public string StopShortcut { get; init => field = value ?? DefaultStopShortcut; } = DefaultStopShortcut;
    public bool StartWithWindows { get; init; } = true;
    public bool CheckForUpdates { get; init; } = true;
    public List<PinnedItem> Pins { get; init => field = value ?? []; } = [];
    public Dictionary<string, AppState> Apps { get; init => field = value ?? []; } = [];
    /// <summary>The modules that come with Deck that it has added, so one the user removes is not added again.</summary>
    public List<string> ModulesAdded { get; init => field = value ?? []; } = [];
    /// <summary>Builds lists read after the one in Deck's repository, such as a file on OneDrive for an app that is not public.</summary>
    public List<string> AppLists { get; init => field = value ?? []; } = [];

    /// <summary>Keeps settings written by a newer version of Deck.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
}

using System.ComponentModel;
using System.Text.RegularExpressions;

namespace Deck.Core.Apps;

public enum AppKind { BuiltIn, Panel, Window, Module }

public sealed record AppAction(string Id, string Label);

public sealed partial record AppDescriptor(
    string Id,
    string Name,
    AppKind Kind,
    string Icon,
    IReadOnlyList<AppAction> Actions,
    IReadOnlyList<SettingDefinition> Settings)
{
    /// <summary>Everything the user must agree to before the app may run. Empty for Deck's own tools.</summary>
    public IReadOnlyList<string> Asks { get; init; } = [];

    public string Version { get; init; } = "";

    /// <summary>Its version and author, for an added app.</summary>
    public string? About { get; init; }

    /// <summary>The app's own picture, used instead of the font icon.</summary>
    public string? IconFile { get; init; }

    /// <summary>Ids become folder names, so they are limited to names that are safe on disk.</summary>
    public static bool IsValidId(string id) => id.Length <= 64 && SafeId().IsMatch(id) && !ReservedName().IsMatch(id);

    [GeneratedRegex(@"\A[a-z0-9]+([.-][a-z0-9]+)*\z")]
    private static partial Regex SafeId();

    [GeneratedRegex(@"\A(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|\z)")]
    private static partial Regex ReservedName();
}

/// <summary>An app that opens its own window instead of a panel.</summary>
public interface ILaunchedApp
{
    /// <summary>Starts the app, or brings it forward. Returns a message for the user when it could not.</summary>
    string? Launch(AppSettings settings, string? actionId);
}

/// <summary>An app that works by itself until it is stopped, which the toolbar must show.</summary>
public interface IRunningApp : INotifyPropertyChanged
{
    bool IsRunning { get; }
}

public interface IDeckApp
{
    AppDescriptor Descriptor { get; }

    /// <summary>Creates the view shown in the toolbar panel.</summary>
    object CreatePanel(AppSettings settings);

    void Invoke(string actionId);
}

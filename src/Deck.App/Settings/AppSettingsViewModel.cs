using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.Core.Apps;

namespace Deck.App.Settings;

/// <summary>Icons people can choose for an app or pin, from the Windows icon font.</summary>
public static class IconChoices
{
    public static IReadOnlyList<string> All { get; } =
    [
        "\uE80F", "\uE8B7", "\uE8A5", "\uE71B", "\uE774", "\uE715", "\uE787", "\uE823", "\uE8D4", "\uE77B",
        "\uE722", "\uE714", "\uE8D6", "\uE7FC", "\uE943", "\uE756", "\uE90F", "\uE713", "\uE734", "\uEB51",
        "\uE753", "\uE896", "\uE749", "\uE8EF", "\uE9D9", "\uE70F", "\uE8FD", "\uE962", "\uE765", "\uE945", "\uE916",
    ];
}

/// <summary>The editor for one declared setting.</summary>
public sealed partial class SettingEditorViewModel(SettingDefinition definition, AppSettings settings) : ObservableObject
{
    private string? rejectedText;

    public SettingType Type => definition.Type;
    public string Label => definition.Label;
    public string Key => definition.Key;
    public IReadOnlyList<string> Choices => definition.Choices ?? [];
    public string? Hint => Type == SettingType.Secret ? "Kept in Windows Credential Manager, on this PC only." : definition.Local ? "Kept on this PC only." : null;

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Text that was refused stays visible, so the user can correct it.</summary>
    public string Text
    {
        get => rejectedText ?? (Type switch
        {
            SettingType.Number => settings.Get<double>(Key).ToString(CultureInfo.CurrentCulture),
            SettingType.Toggle or SettingType.Secret => "",
            _ => settings.Get<string>(Key),
        });
        set
        {
            if (Type == SettingType.Secret)
            {
                SetSecret(value);
                return;
            }

            var json = Type == SettingType.Number && double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var number) && double.IsFinite(number)
                ? SettingDefinition.Json(number)
                : SettingDefinition.Json(value);
            Set(json, value);
            OnPropertyChanged();
        }
    }

    /// <summary>True when a secret is stored. The secret itself is never shown.</summary>
    public bool IsSaved => Type == SettingType.Secret && settings.GetSecret(Key) is not null;

    [RelayCommand]
    private void ForgetSecret() => SetSecret("");

    private void SetSecret(string value)
    {
        // A refused secret is not kept on screen, unlike other text.
        try
        {
            if (!settings.TrySetSecret(Key, value, out var error))
                Error = error;
        }
        catch (Win32Exception e)
        {
            Error = $"Windows could not save this: {e.Message}";
        }
    }

    public bool IsOn
    {
        get => Type == SettingType.Toggle && settings.Get<bool>(Key);
        set
        {
            Set(SettingDefinition.Json(value), null);
            OnPropertyChanged();
        }
    }

    public void Refresh()
    {
        rejectedText = null;
        Error = null;
        OnPropertyChanged(string.Empty);
    }

    private void Set(JsonElement value, string? typed)
    {
        // A successful save calls Refresh, which clears the previous message.
        if (settings.TrySet(Key, value, out var error))
            return;
        (rejectedText, Error) = (typed, error);
    }
}

/// <summary>The settings window for one app: the parts every app has, then the app's own.</summary>
public sealed partial class AppSettingsViewModel : ObservableObject, IDisposable
{
    private readonly AppDescriptor app;
    private readonly AppSettings settings;
    private readonly AppCatalog catalog;
    private readonly ShortcutManager shortcuts;

    public AppSettingsViewModel(AppDescriptor app, AppSettings settings, AppCatalog catalog, ShortcutManager shortcuts)
    {
        (this.app, this.settings, this.catalog, this.shortcuts) = (app, settings, catalog, shortcuts);
        Editors = [.. app.Settings.Select(s => new SettingEditorViewModel(s, settings))];
        settings.Changed += OnSettingChanged;
    }

    public string Title => $"{app.Name} settings";
    public string Name => app.Name;
    public string DefaultIcon => app.Icon;
    public string? About => app.About;

    /// <summary>What the user agreed to when the app was added.</summary>
    public string? Agreed => app.Kind == AppKind.BuiltIn ? null : app.Asks.Count == 0 ? "Nothing" : string.Join(Environment.NewLine, AppAsk.Describe(app));
    public IReadOnlyList<SettingEditorViewModel> Editors { get; }

    public string? Notice => settings.DamagedCopyPath is { } copy
        ? $"The saved settings could not be read, so defaults are in use. The damaged file was kept as {Path.GetFileName(copy)}."
        : null;

    /// <summary>Null means the app's own icon.</summary>
    public string? Icon
    {
        get => catalog.StateOf(app.Id).Icon;
        set
        {
            catalog.Update(app.Id, s => s with { Icon = value });
            OnPropertyChanged();
        }
    }

    public string Shortcut
    {
        get => catalog.StateOf(app.Id).Shortcut ?? "";
        set
        {
            ShortcutError = shortcuts.SetApp(app.Id, value);
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial string? ShortcutError { get; private set; }

    public void Dispose() => settings.Changed -= OnSettingChanged;

    [RelayCommand]
    private void UseDefaultIcon() => Icon = null;

    [RelayCommand]
    private void Reset()
    {
        settings.Reset();
        Icon = null;
        Shortcut = "";
    }

    private void OnSettingChanged(string key) => Editors.FirstOrDefault(e => e.Key == key)?.Refresh();
}

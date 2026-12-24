using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.App.Settings;
using Deck.Core.Apps;

namespace Deck.App.Tools;

/// <summary>A tool's panel: its main settings, one button and what it is doing.</summary>
public sealed partial class ToolPanelViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings settings;

    public ToolPanelViewModel(Tool tool, AppSettings settings)
    {
        (Tool, this.settings) = (tool, settings);
        Editors = [.. tool.MainSettings.Select(key => new SettingEditorViewModel(tool.Descriptor.Settings.First(s => s.Key == key), settings))];
        settings.Changed += OnSettingChanged;
        tool.PropertyChanged += OnToolChanged;
    }

    public Tool Tool { get; }
    public IReadOnlyList<SettingEditorViewModel> Editors { get; }
    public string ButtonText => Tool.IsRunning ? "Stop" : Tool.StartText;
    public bool CanEdit => !Tool.IsRunning || Tool.ReadsSettingsWhileRunning;
    public bool CanPickPoint => Tool is AutoClicker;

    public void Dispose()
    {
        settings.Changed -= OnSettingChanged;
        Tool.PropertyChanged -= OnToolChanged;
    }

    [RelayCommand]
    private void Toggle()
    {
        if (Tool.IsRunning)
            Tool.Stop();
        else
            Tool.Start();
    }

    [RelayCommand]
    private void PickPoint() => (Tool as AutoClicker)?.PickPoint();

    private void OnSettingChanged(string key)
    {
        Editors.FirstOrDefault(e => e.Key == key)?.Refresh();
        OnPropertyChanged(nameof(ButtonText));
    }

    private void OnToolChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Tool.IsRunning))
            return;
        OnPropertyChanged(nameof(ButtonText));
        OnPropertyChanged(nameof(CanEdit));
    }
}

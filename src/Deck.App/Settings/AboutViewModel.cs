using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.App.Updates;
using Deck.Core.Settings;

namespace Deck.App.Settings;

/// <summary>The version in use, and how to get the next one.</summary>
public sealed partial class AboutViewModel : ObservableObject, IDisposable
{
    private readonly UpdateService updates;
    private readonly LiveSettings<MachineSettings> machine;
    private readonly Action restart;
    private readonly Action<string> openLink;

    public AboutViewModel(UpdateService updates, LiveSettings<MachineSettings> machine, Action restart, Action<string> openLink)
    {
        (this.updates, this.machine, this.restart, this.openLink) = (updates, machine, restart, openLink);
        updates.Changed += Refresh;
        machine.Changed += Refresh;
    }

    public string Version => $"Deck {BuildInfo.Version}";
    public bool CanUpdate => updates.State != UpdateState.NotInstalled;
    public bool IsReady => updates.State == UpdateState.Ready;

    public bool CheckForUpdates
    {
        get => machine.Current.CheckForUpdates;
        set => machine.Update(m => m with { CheckForUpdates = value });
    }

    public string Status
    {
        get
        {
            var status = updates.State switch
            {
                UpdateState.NotInstalled => "This copy was not installed with the setup program, so it does not update itself.",
                UpdateState.Checking => "Checking...",
                UpdateState.Downloading => $"Downloading Deck {updates.Version}...",
                UpdateState.Ready when CheckForUpdates => $"Deck {updates.Version} is ready. It is put in place when you restart Deck, now or later.",
                UpdateState.Ready => $"Deck {updates.Version} is ready. It is put in place when you press the button.",
                UpdateState.Failed => updates.Problem!,
                _ when updates.Checked is { } at => $"This is the newest version. Checked at {at.ToLocalTime():t}.",
                _ => "Not checked since Deck started.",
            };
            return updates.State == UpdateState.Ready && updates.Problem is { } problem ? $"{status} {problem}" : status;
        }
    }

    public void Dispose()
    {
        updates.Changed -= Refresh;
        machine.Changed -= Refresh;
    }

    [RelayCommand]
    private Task CheckNowAsync() => updates.CheckAsync();

    [RelayCommand]
    private void Restart() => restart();

    /// <summary>Opens a page of the project, such as "releases".</summary>
    [RelayCommand]
    private void OpenPage(string page) => openLink($"{BuildInfo.Repository}/{page}".TrimEnd('/'));

    private void Refresh() => OnPropertyChanged(string.Empty);
}

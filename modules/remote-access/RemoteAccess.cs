using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using Deck.App.Platform;
using Deck.App.Tools;
using Deck.Core.Apps;

namespace Deck.Modules.RemoteAccess;

/// <summary>Reaches another PC that runs Deck, to browse the folders it shares and move files.</summary>
public sealed partial class RemoteAccess : ObservableObject, IDeckApp, IRunningApp
{
    private readonly Log log;

    public RemoteAccess(AppDescriptor descriptor, ToolServices services, Log log)
    {
        Descriptor = descriptor with { Icon = "\uE8AF" };
        Settings = services.Settings(descriptor);
        this.log = log;
    }

    public AppDescriptor Descriptor { get; }
    public AppSettings Settings { get; }

    /// <summary>True while this PC accepts connections.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    public object CreatePanel(AppSettings settings) => new TextBlock { Text = "Remote access" };

    public void Invoke(string actionId)
    {
    }
}

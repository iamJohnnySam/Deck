using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.App.Platform;
using Deck.Core.GitHub;

namespace Deck.App.Notes;

/// <summary>Signing in to GitHub with a browser: a code to type there, and then which repositories Deck may use.</summary>
public sealed partial class GitHubSignInViewModel : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource closed = new();
    private readonly DeviceFlow flow;
    private readonly GitHubSignIn signIn;
    private readonly string appName;
    private readonly Action<string> openLink;
    private readonly Action<string> copy;

    /// <param name="appName">The GitHub App's name in its address, or empty when it is not known.</param>
    public GitHubSignInViewModel(DeviceFlow flow, GitHubSignIn signIn, string appName, Action<string> openLink, Action<string> copy)
    {
        (this.flow, this.signIn, this.appName, this.openLink, this.copy) = (flow, signIn, appName, openLink, copy);
        IsDone = signIn.HasBrowserToken;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaiting))]
    public partial string Code { get; private set; } = "";

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsDone { get; private set; }

    [ObservableProperty]
    public partial bool CanTryAgain { get; private set; }

    /// <summary>Whether there is a code to type.</summary>
    public bool IsWaiting => Code.Length > 0;
    public bool CanChooseRepositories => appName.Length > 0;

    [RelayCommand]
    public async Task StartAsync()
    {
        (IsDone, CanTryAgain, Message) = (false, false, "Asking GitHub for a code...");
        try
        {
            var code = await flow.StartAsync(closed.Token);
            (Code, Message) = (code.UserCode, "");
            var token = await flow.WaitAsync(code, closed.Token);
            // The window may have been closed just as the answer came.
            if (closed.IsCancellationRequested)
                return;
            signIn.SignedIn(token);
            IsDone = true;
        }
        catch (GitHubException e)
        {
            (Message, CanTryAgain) = (e.Message, true);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Code = "";
        }
    }

    public void Dispose() => closed.Cancel();

    [RelayCommand]
    private void CopyAndOpen()
    {
        copy(Code);
        openLink(DeviceFlow.Page);
    }

    [RelayCommand]
    private void ChooseRepositories() => openLink($"https://github.com/apps/{appName}/installations/new");
}

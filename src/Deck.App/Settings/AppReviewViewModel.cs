using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.App.Apps;
using Deck.Core.Apps;

namespace Deck.App.Settings;

/// <summary>Asks before an app is added, updated, turned on or removed, showing what it would mean.</summary>
public sealed partial class AppReviewViewModel : ObservableObject, IDisposable
{
    private const string ProgramWarning = "This app is a program. It can do anything you can do on this PC, and Deck cannot limit it. Only continue if you trust where it came from.";
    private const string ModuleWarning = "This app runs inside Deck. It can do anything you can do on this PC, and Deck cannot limit it. Only continue if you trust where it came from.";
    private AppPackage? package;
    private Func<string?>? confirm;
    private bool disposed;

    private AppReviewViewModel(string title) => Title = title;

    public string Title { get; private set; }
    public string? About { get; private set; }
    public string? Text { get; private set; }
    public IReadOnlyList<string> Asks { get; private set; } = [];
    public bool HasAsks => Asks.Count > 0;
    public string? Warning { get; private set; }
    public IReadOnlyList<string> Problems { get; private set; } = [];
    public bool HasProblems => Problems.Count > 0;

    /// <summary>An extra choice, off unless the user ticks it.</summary>
    public string? Option { get; private set; }
    public bool OptionChosen { get; set; }
    public string ConfirmLabel { get; private set; } = "Add";

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Finishes when a folder or zip has been checked.</summary>
    public Task Ready { get; private set; } = Task.CompletedTask;

    public event Action? Done;

    public static AppReviewViewModel ForAdding(AppManager manager, string path)
    {
        var review = new AppReviewViewModel("Checking the app...");
        review.Ready = review.CheckAsync(manager, path);
        return review;
    }

    public static AppReviewViewModel ForApproval(AppManager manager, string id)
    {
        var app = manager.Catalog.All.First(a => a.Descriptor.Id == id).Descriptor;
        var review = new AppReviewViewModel($"Turn on {app.Name}?") { About = app.About, ConfirmLabel = "Turn on" };
        review.ShowAsks(app, manager.Catalog.StateOf(id).Approved);
        review.confirm = () =>
        {
            manager.Catalog.Approve(id);
            return null;
        };
        return review;
    }

    public static AppReviewViewModel ForRemoval(AppManager manager, string id)
    {
        var app = manager.Catalog.All.First(a => a.Descriptor.Id == id).Descriptor;
        var review = new AppReviewViewModel($"Remove {app.Name}?")
        {
            About = app.About,
            Text = "Its settings, saved data and passwords are kept, in case you add it again.",
            Option = "Also delete its settings, saved data and passwords here, and its settings and saved data in your save folder and on your other PCs. This cannot be undone.",
            ConfirmLabel = "Remove",
        };
        review.confirm = () => manager.Remove(id, review.OptionChosen);
        return review;
    }

    public void Dispose()
    {
        disposed = true;
        package?.Dispose();
        package = null;
    }

    private async Task CheckAsync(AppManager manager, string path)
    {
        var (opened, problems) = await Task.Run(() => (manager.Open(path, out var found), found));
        if (disposed)
        {
            opened?.Dispose();
            return;
        }

        package = opened;
        if (opened is null)
            (Title, Problems) = ("This app cannot be added", problems);
        else
            Show(manager, opened);
        OnPropertyChanged(string.Empty);
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    private void Show(AppManager manager, AppPackage opened)
    {
        var app = opened.Manifest.Describe(opened.Folder);
        var current = manager.Catalog.All.FirstOrDefault(a => a.Descriptor.Id == app.Id)?.Descriptor;
        Title = current is null ? $"Add {app.Name}?" : $"Update {app.Name}?";
        ConfirmLabel = current is null ? "Add and turn on" : "Update";
        About = current is null ? app.About : opened.Manifest.UpdateFrom(current.Version);
        ShowAsks(app, current is null ? null : manager.Catalog.StateOf(app.Id).Approved);
        confirm = () => manager.Install(opened);
    }

    private void ShowAsks(AppDescriptor app, IReadOnlyList<string>? agreed)
    {
        Asks = AppAsk.Describe(app, agreed);
        Text = HasAsks ? "It asks to:" : "It asks for nothing beyond showing itself in Deck.";
        Warning = app.Kind switch { AppKind.Window => ProgramWarning, AppKind.Module => ModuleWarning, _ => null };
    }

    private bool CanConfirm() => confirm is not null;

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        Error = confirm!();
        if (Error is null)
            Done?.Invoke();
    }

    [RelayCommand]
    private void Cancel() => Done?.Invoke();
}

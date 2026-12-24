using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.Core.GitHub;
using Deck.Core.Notes;

namespace Deck.App.Notes;

public sealed partial class LabelChoice(IssueLabel label, bool isOn, Action changed) : ObservableObject
{
    public IssueLabel Label => label;
    public string Name => label.Name;
    public string Colour => label.Colour;

    [ObservableProperty]
    public partial bool IsOn { get; set; } = isOn;

    partial void OnIsOnChanged(bool value) => changed();
}

/// <summary>What a GitHub note adds to a note: its repository, the open issues, and an issue being written.</summary>
public sealed partial class GitHubNoteViewModel : ObservableObject, IDisposable
{
    private readonly NoteViewModel note;
    private readonly GitHubFeeds feeds;
    private readonly Action<string> openLink;
    private GitHubFeed? feed;
    private readonly IssueSender sender;
    private string shownRepository = "";
    private (GitHubFeed Feed, int Generation)? labelsFrom;
    private bool isChanging;

    public GitHubNoteViewModel(NoteViewModel note, GitHubFeeds feeds, Action<string> openLink)
    {
        (this.note, this.feeds, this.openLink) = (note, feeds, openLink);
        sender = feeds.SenderFor(note.Id);
        sender.Changed += ShowSender;
        sender.BecameUnclear += StopWriting;
        NoteChanged();
    }

    private IssueDraft Draft => note.Note.Draft ?? new();

    [ObservableProperty]
    public partial string RepositoryText { get; set; } = "";

    [ObservableProperty]
    public partial string RepositoryError { get; private set; } = "";

    public bool HasRepository => feed is not null && !isChanging;
    public bool IsChoosing => !HasRepository;
    public bool CanCancelChange => isChanging;
    public IReadOnlyList<Issue> Issues => feed?.List.Issues ?? [];
    public bool IsBusy => feed?.IsBusy == true;

    /// <summary>What the list is, how old it is, and what went wrong.</summary>
    public string Status
    {
        get
        {
            if (feed is null)
                return "";
            var problem = feed.Problem is { } p ? p.Message + (p.RetryAt is { } at ? $" Trying again at {at.ToLocalTime():t}." : "") : null;
            if (feed.List.Fetched is not { } fetched)
                return problem ?? "Loading issues...";
            var age = Age(feeds.Now - fetched);
            return problem is not null ? $"{problem} These issues are from {age}."
                : (Issues.Count, feed.List.HasMore) switch
                {
                    (0, _) => $"No open issues, updated {age}",
                    (1, false) => $"1 open issue, updated {age}",
                    (var n, true) => $"The newest {n} open issues, updated {age}",
                    (var n, _) => $"{n} open issues, updated {age}",
                };
        }
    }

    /// <summary>A different sign-in may solve what went wrong.</summary>
    public bool IsSignInOffered => MaySignInHelp(feed?.Problem?.Problem) || MaySignInHelp(sender.Problem);
    public bool IsChangeOffered => feed?.Problem?.Problem == GitHubProblem.NotFound;

    public string DraftTitle
    {
        get => Draft.Title;
        set => SaveDraft(d => d with { Title = value });
    }

    public string DraftBody
    {
        get => Draft.Body;
        set => SaveDraft(d => d with { Body = value });
    }

    public bool HasDraft => note.Note.Draft is not null;
    public string WriteText => HasDraft ? "Continue the draft" : "New issue";

    [ObservableProperty]
    public partial IReadOnlyList<LabelChoice> Labels { get; private set; } = [];

    /// <summary>Whether the form for a new issue is open. Closing it keeps the draft.</summary>
    [ObservableProperty]
    public partial bool IsWriting { get; set; }

    public bool IsSending => sender.IsSending;
    public string SendText => IsSending ? "Adding..." : "Add issue";
    public string Notice => sender.Notice;

    /// <summary>What went wrong with sending, or a warning that the draft may have been added earlier.</summary>
    public string SendError => sender.Error.Length > 0 ? sender.Error
        : !IsSending && Draft.SentAt is { } at ? $"This may already have been added on {at.ToLocalTime():g}. Look for it in the list before sending again."
        : "";

    /// <summary>Call once a second.</summary>
    public void Tick()
    {
        feed?.RefreshIfDue();
        OnPropertyChanged(nameof(Status));
    }

    /// <summary>Call when the note changed, here or on another PC.</summary>
    public void NoteChanged()
    {
        if (note.Note.Repository != shownRepository)
        {
            shownRepository = note.Note.Repository;
            if (feed is not null)
                feed.Changed -= ShowFeed;
            feed = RepositoryName.TryParse(shownRepository, out var repository) ? feeds.For(repository!) : null;
            (RepositoryText, Labels, labelsFrom, isChanging) = (shownRepository, [], null, false);
            if (feed is not null)
            {
                feed.Changed += ShowFeed;
                feed.RefreshIfDue();
            }

            if (IsWriting)
                _ = LoadLabelsAsync();
        }

        if (!Labels.Where(l => l.IsOn).Select(l => l.Name).ToHashSet().SetEquals(Draft.Labels))
            ShowLabels([.. Labels.Select(l => l.Label)]);
        OnPropertyChanged(string.Empty);
    }

    public void Dispose()
    {
        sender.Changed -= ShowSender;
        sender.BecameUnclear -= StopWriting;
        if (feed is not null)
            feed.Changed -= ShowFeed;
    }

    [RelayCommand]
    private void ShowIssues()
    {
        if (!RepositoryName.TryParse(RepositoryText, out var repository))
        {
            RepositoryError = "Enter a repository as owner/name, or paste its address.";
            return;
        }

        (RepositoryError, isChanging) = ("", false);
        note.SaveGitHub(n => n with { Repository = repository!.ToString() });
        NoteChanged();
    }

    [RelayCommand]
    private void Refresh() => _ = feed?.RefreshAsync();

    /// <summary>Goes back to choosing a repository. The old one stays until another is chosen, and the draft stays too.</summary>
    [RelayCommand]
    private void ChangeRepository()
    {
        if (IsSending)
            return;
        (isChanging, RepositoryText, RepositoryError) = (true, shownRepository, "");
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void CancelChange()
    {
        (isChanging, RepositoryError) = (false, "");
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Open(Issue issue) => OpenAddress(issue.Url);

    [RelayCommand]
    private void OpenRepository() => OpenAddress($"https://github.com/{feed?.Repository}/issues");

    [RelayCommand]
    private void Write() => IsWriting = true;

    [RelayCommand]
    private void StopWriting() => IsWriting = false;

    [RelayCommand]
    private Task SendAsync() => feed is null ? Task.CompletedTask : sender.SendAsync(note.Store, feed);

    partial void OnIsWritingChanged(bool value)
    {
        if (value)
        {
            sender.Clear();
            _ = LoadLabelsAsync();
        }
    }

    private async Task LoadLabelsAsync()
    {
        if (feed is not { } from || labelsFrom == (from, from.Generation))
            return;
        var asked = from.Generation;
        try
        {
            var found = await from.GetLabelsAsync();
            if (feed != from || asked != from.Generation)
                return;
            labelsFrom = (from, asked);
            ShowLabels(found);
        }
        catch (GitHubException)
        {
            // An issue can be added without labels, and the list already says what is wrong.
            if (feed == from)
                ShowLabels([]);
        }
    }

    /// <summary>Shows these, and any in the draft that are not among them.</summary>
    private void ShowLabels(IReadOnlyList<IssueLabel> known)
    {
        var chosen = Draft.Labels;
        Labels = [.. known.Concat(chosen.Except(known.Select(l => l.Name)).Select(l => new IssueLabel(l, "")))
            .Select(l => new LabelChoice(l, chosen.Contains(l.Name), SaveLabels))];
    }

    private void SaveLabels() => SaveDraft(d => d with { Labels = [.. Labels.Where(l => l.IsOn).Select(l => l.Name)] });

    private void SaveDraft(Func<IssueDraft, IssueDraft> change)
    {
        var draft = change(Draft);
        note.SaveGitHub(n => n with { Draft = draft is { Title: "", Body: "", Labels.Count: 0 } ? null : draft });
        sender.Clear();
        OnPropertyChanged(nameof(DraftTitle));
        OnPropertyChanged(nameof(DraftBody));
        OnPropertyChanged(nameof(HasDraft));
        OnPropertyChanged(nameof(WriteText));
    }

    private void OpenAddress(string address)
    {
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri is { Scheme: "https", Host: "github.com" })
            openLink(uri.AbsoluteUri);
    }

    private void ShowFeed()
    {
        OnPropertyChanged(nameof(Issues));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsSignInOffered));
        OnPropertyChanged(nameof(IsChangeOffered));
        // Another sign-in may see other labels.
        if (IsWriting && !IsBusy && feed?.Problem is null)
            _ = LoadLabelsAsync();
    }

    private void ShowSender()
    {
        OnPropertyChanged(nameof(IsSending));
        OnPropertyChanged(nameof(SendText));
        OnPropertyChanged(nameof(SendError));
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(IsSignInOffered));
        if (!IsSending && !HasDraft && Notice.Length > 0)
            IsWriting = false;
    }

    private static bool MaySignInHelp(GitHubProblem? problem) => problem is GitHubProblem.SignIn or GitHubProblem.NotFound or GitHubProblem.NotAllowed;

    private static string Age(TimeSpan age) => age switch
    {
        { TotalMinutes: < 1 } => "just now",
        { TotalMinutes: < 2 } => "1 minute ago",
        { TotalHours: < 1 } => $"{(int)age.TotalMinutes} minutes ago",
        { TotalHours: < 2 } => "1 hour ago",
        { TotalDays: < 1 } => $"{(int)age.TotalHours} hours ago",
        { TotalDays: < 2 } => "1 day ago",
        _ => $"{(int)age.TotalDays} days ago",
    };
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.Core.GitHub;
using Deck.Core.Notes;

namespace Deck.App.Notes;

public sealed partial class LabelChoice(IssueLabel label, bool isOn, Action changed) : ObservableObject
{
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
    private string shownRepository = "";
    private GitHubProblem? sendProblem;

    public GitHubNoteViewModel(NoteViewModel note, GitHubFeeds feeds, Action<string> openLink)
    {
        (this.note, this.feeds, this.openLink) = (note, feeds, openLink);
        NoteChanged();
    }

    private IssueDraft Draft => note.Note.Draft ?? new();

    [ObservableProperty]
    public partial string RepositoryText { get; set; } = "";

    [ObservableProperty]
    public partial string RepositoryError { get; private set; } = "";

    public bool HasRepository => feed is not null;
    public bool IsChoosing => feed is null;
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
    public bool IsSignInOffered => MaySignInHelp(feed?.Problem?.Problem) || (SendError.Length > 0 && MaySignInHelp(sendProblem));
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

    [ObservableProperty]
    public partial bool IsSending { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignInOffered))]
    public partial string SendError { get; private set; } = "";

    /// <summary>Good news, such as the number of the issue just added.</summary>
    [ObservableProperty]
    public partial string Notice { get; private set; } = "";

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
            (RepositoryText, Labels, Notice, SendError) = (shownRepository, [], "", "");
            if (feed is not null)
            {
                feed.Changed += ShowFeed;
                feed.RefreshIfDue();
            }

            if (IsWriting)
                _ = LoadLabelsAsync();
        }

        OnPropertyChanged(string.Empty);
    }

    public void Dispose()
    {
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

        RepositoryError = "";
        note.SaveGitHub(n => n with { Repository = repository!.ToString() });
        NoteChanged();
    }

    [RelayCommand]
    private void Refresh() => _ = feed?.RefreshAsync();

    /// <summary>Goes back to choosing a repository. The draft stays.</summary>
    [RelayCommand]
    private void ChangeRepository()
    {
        if (IsSending)
            return;
        var was = shownRepository;
        note.SaveGitHub(n => n with { Repository = "" });
        NoteChanged();
        RepositoryText = was;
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
    private async Task SendAsync()
    {
        if (feed is not { } to || IsSending)
            return;
        var draft = Draft;
        if (string.IsNullOrWhiteSpace(draft.Title))
        {
            sendProblem = null;
            SendError = "Give the issue a title.";
            return;
        }

        (IsSending, SendError, Notice) = (true, "", "");
        try
        {
            var made = await to.AddAsync(draft.Title, draft.Body, draft.Labels);
            // Anything typed since it was sent is not in the issue, so it stays.
            if (Draft == draft)
            {
                note.SaveGitHub(n => n with { Draft = null });
                foreach (var label in Labels)
                    label.IsOn = false;
                IsWriting = false;
            }

            Notice = draft.Labels.Except(made.Labels.Select(l => l.Name), StringComparer.OrdinalIgnoreCase).Any()
                ? $"Added as #{made.Number}, but without its labels. Your sign-in cannot set them."
                : $"Added as #{made.Number}.";
        }
        catch (GitHubException e)
        {
            sendProblem = e.Problem;
            SendError = e.Message;
            if (e.Problem == GitHubProblem.Unclear)
                await to.RefreshAsync();
        }
        finally
        {
            IsSending = false;
            OnPropertyChanged(string.Empty);
        }
    }

    partial void OnIsWritingChanged(bool value)
    {
        if (value)
        {
            Notice = "";
            _ = LoadLabelsAsync();
        }
    }

    private async Task LoadLabelsAsync()
    {
        if (feed is not { } from || Labels.Count > 0)
            return;
        IReadOnlyList<IssueLabel> found = [];
        try
        {
            found = await from.GetLabelsAsync();
        }
        catch (GitHubException)
        {
            // An issue can be added without labels, and the list already says what is wrong.
        }

        if (feed != from)
            return;
        var chosen = Draft.Labels;
        Labels = [.. found.Concat(chosen.Except(found.Select(l => l.Name)).Select(l => new IssueLabel(l, "")))
            .Select(l => new LabelChoice(l, chosen.Contains(l.Name), SaveLabels))];
    }

    private void SaveLabels() => SaveDraft(d => d with { Labels = [.. Labels.Where(l => l.IsOn).Select(l => l.Name)] });

    private void SaveDraft(Func<IssueDraft, IssueDraft> change)
    {
        var draft = change(Draft);
        note.SaveGitHub(n => n with { Draft = draft is { Title: "", Body: "", Labels.Count: 0 } ? null : draft });
        SendError = "";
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

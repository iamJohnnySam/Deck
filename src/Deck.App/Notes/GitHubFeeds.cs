using Deck.App.Platform;
using Deck.Core.GitHub;
using Deck.Core.Storage;

namespace Deck.App.Notes;

/// <summary>One repository's open issues, shared by every note that shows it. Lives on the UI thread.</summary>
public sealed class GitHubFeed
{
    private static readonly TimeSpan Settling = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryWhenOffline = TimeSpan.FromMinutes(1);
    private readonly GitHubFeeds feeds;
    private readonly string cacheFile;
    private DateTimeOffset nextAt;
    private DateTimeOffset? notBefore;
    private CancellationTokenSource? running;
    private IReadOnlyList<IssueLabel>? labels;
    private readonly List<(Issue Issue, DateTimeOffset At)> added = [];

    internal GitHubFeed(GitHubFeeds feeds, RepositoryName repository)
    {
        (this.feeds, Repository) = (feeds, repository);
        cacheFile = $"{repository.Owner}/{repository.Name}.json".ToLowerInvariant();
        List = feeds.ReadCache(cacheFile);
    }

    public RepositoryName Repository { get; }
    public IssueList List { get; private set; }
    public GitHubException? Problem { get; private set; }
    public bool IsBusy => running is not null;

    /// <summary>Goes up when the sign-in changes, because what was read before may no longer be right.</summary>
    public int Generation { get; private set; }

    public event Action? Changed;

    public void RefreshIfDue()
    {
        if (!IsBusy && feeds.Now >= nextAt)
            _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (IsBusy || feeds.Now < notBefore)
            return;
        using var mine = running = new CancellationTokenSource();
        var began = feeds.Now;
        nextAt = began + feeds.Every;
        Changed?.Invoke();
        try
        {
            var list = await feeds.Client.GetIssuesAsync(Repository, mine.Token);
            if (running != mine)
                return;
            (Problem, notBefore) = (null, null);
            Take(list, began);
        }
        catch (GitHubException e)
        {
            if (running == mine)
                Failed(e);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (running == mine)
            {
                running = null;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Reads the list now, even if it is being read already.</summary>
    public Task LookAgainAsync()
    {
        running?.Cancel();
        running = null;
        return RefreshAsync();
    }

    public async Task<IReadOnlyList<IssueLabel>> GetLabelsAsync()
    {
        if (labels is not null)
            return labels;
        var asked = Generation;
        try
        {
            var found = await feeds.Client.GetLabelsAsync(Repository);
            if (asked == Generation)
                labels = found;
            return found;
        }
        catch (GitHubException e)
        {
            if (asked == Generation)
                Wait(e);
            throw;
        }
    }

    public async Task<Issue> AddAsync(string title, string body, IReadOnlyList<string> chosen)
    {
        try
        {
            var made = await feeds.Client.CreateIssueAsync(Repository, title, body, chosen);
            added.Add((made, feeds.Now));
            Take(List, feeds.Now);
            Changed?.Invoke();
            return made;
        }
        catch (GitHubException e)
        {
            if (e.Problem == GitHubProblem.SignIn)
                feeds.SignIn.Forget();
            Wait(e);
            throw;
        }
    }

    internal void StartAgain()
    {
        running?.Cancel();
        (running, Problem, notBefore, labels, nextAt, List) = (null, null, null, null, default, new());
        added.Clear();
        Generation++;
        // With nobody listening, the next note to open asks.
        if (Changed is not null)
            _ = RefreshAsync();
    }

    private void Failed(GitHubException problem)
    {
        Problem = problem;
        if (problem.Problem == GitHubProblem.SignIn)
            feeds.SignIn.Forget();
        if (problem.Problem == GitHubProblem.Offline && RetryWhenOffline < feeds.Every)
            nextAt = feeds.Now + RetryWhenOffline;
        Wait(problem);
    }

    private void Wait(GitHubException problem)
    {
        if (problem.RetryAt is not { } retryAt)
            return;
        notBefore = retryAt;
        nextAt = retryAt > nextAt ? retryAt : nextAt;
    }

    private void Take(IssueList list, DateTimeOffset asOf)
    {
        // GitHub can take a moment to list a new issue, and this list may have been asked for before it was added.
        added.RemoveAll(a => a.At < asOf - Settling);
        List<Issue> issues = [.. added.Select(a => a.Issue).Reverse().Where(a => list.Issues.All(i => i.Number != a.Number)), .. list.Issues];
        // The same list stays the same object, so that the note leaves it alone.
        List = list with { Issues = IsSame(issues, List.Issues) ? List.Issues : issues };
        feeds.WriteCache(cacheFile, List);
    }

    private static bool IsSame(List<Issue> a, List<Issue> b) => a.Count == b.Count && a.Zip(b).All(p =>
        (p.First.Number, p.First.Title, p.First.Url) == (p.Second.Number, p.Second.Title, p.Second.Url) && p.First.Labels.SequenceEqual(p.Second.Labels));
}

/// <summary>Hands out one feed per repository, and keeps the last issues on this PC for when it is offline.</summary>
public sealed class GitHubFeeds
{
    private readonly string cacheFolder;
    private readonly JsonFileStore cache;
    private readonly TimeProvider clock;
    private readonly Func<TimeSpan> every;
    private readonly Dictionary<string, IssueSender> senders = [];
    private readonly Dictionary<string, GitHubFeed> feeds = new(StringComparer.OrdinalIgnoreCase);

    public GitHubFeeds(GitHubClient client, GitHubSignIn signIn, string cacheFolder, TimeProvider clock, Func<TimeSpan> every)
    {
        (Client, SignIn, this.cacheFolder, cache, this.clock, this.every) = (client, signIn, cacheFolder, new(cacheFolder, clock), clock, every);
        signIn.Changed += () =>
        {
            // Another sign-in may not be allowed to see what this one saw.
            ClearCache();
            foreach (var feed in feeds.Values.ToList())
                feed.StartAgain();
        };
    }

    public DateTimeOffset Now => clock.GetUtcNow();
    internal GitHubClient Client { get; }
    internal GitHubSignIn SignIn { get; }
    internal TimeSpan Every => every();

    public GitHubFeed For(RepositoryName repository)
    {
        if (!feeds.TryGetValue(repository.ToString(), out var feed))
            feeds[repository.ToString()] = feed = new(this, repository);
        return feed;
    }

    public IssueSender SenderFor(string noteId)
    {
        if (!senders.TryGetValue(noteId, out var sender))
            senders[noteId] = sender = new(this, noteId);
        return sender;
    }

    private void ClearCache()
    {
        try
        {
            if (Directory.Exists(cacheFolder))
                Directory.Delete(cacheFolder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // The issues can always be fetched again, so a cache that cannot be used is no problem.
    internal IssueList ReadCache(string file)
    {
        try
        {
            return cache.Load<IssueList>(file).Value;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    internal void WriteCache(string file, IssueList list)
    {
        try
        {
            cache.Save(file, list);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

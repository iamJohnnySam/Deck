using Deck.App.Platform;
using Deck.Core.GitHub;
using Deck.Core.Storage;

namespace Deck.App.Notes;

/// <summary>One repository's open issues, shared by every note that shows it. Lives on the UI thread.</summary>
public sealed class GitHubFeed
{
    private static readonly TimeSpan RetryWhenOffline = TimeSpan.FromMinutes(1);
    private readonly GitHubFeeds feeds;
    private readonly string cacheFile;
    private DateTimeOffset nextAt;
    private DateTimeOffset? notBefore;
    private CancellationTokenSource? running;
    private IReadOnlyList<IssueLabel>? labels;

    internal GitHubFeed(GitHubFeeds feeds, RepositoryName repository)
    {
        (this.feeds, Repository) = (feeds, repository);
        cacheFile = $"{repository.Owner}--{repository.Name}.json".ToLowerInvariant();
        List = feeds.ReadCache(cacheFile);
    }

    public RepositoryName Repository { get; }
    public IssueList List { get; private set; }
    public GitHubException? Problem { get; private set; }
    public bool IsBusy => running is not null;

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
        nextAt = feeds.Now + feeds.Every;
        Changed?.Invoke();
        try
        {
            var list = await feeds.Client.GetIssuesAsync(Repository, mine.Token);
            if (running != mine)
                return;
            (List, Problem, notBefore) = (list, null, null);
            feeds.WriteCache(cacheFile, list);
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

    public async Task<IReadOnlyList<IssueLabel>> GetLabelsAsync() => labels ??= await feeds.Client.GetLabelsAsync(Repository);

    public async Task<Issue> AddAsync(string title, string body, IReadOnlyList<string> chosen)
    {
        try
        {
            var made = await feeds.Client.CreateIssueAsync(Repository, title, body, chosen);
            List = List with { Issues = [made, .. List.Issues.Where(i => i.Number != made.Number)] };
            feeds.WriteCache(cacheFile, List);
            Changed?.Invoke();
            return made;
        }
        catch (GitHubException e) when (e.Problem == GitHubProblem.SignIn)
        {
            feeds.SignIn.Forget();
            throw;
        }
    }

    internal void StartAgain()
    {
        running?.Cancel();
        (running, Problem, notBefore, labels, nextAt) = (null, null, null, null, default);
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
        if (problem.RetryAt is { } retryAt)
        {
            notBefore = retryAt;
            nextAt = retryAt > nextAt ? retryAt : nextAt;
        }
    }
}

/// <summary>Hands out one feed per repository, and keeps the last issues on this PC for when it is offline.</summary>
public sealed class GitHubFeeds
{
    private readonly JsonFileStore cache;
    private readonly TimeProvider clock;
    private readonly Func<TimeSpan> every;
    private readonly Dictionary<string, GitHubFeed> feeds = new(StringComparer.OrdinalIgnoreCase);

    public GitHubFeeds(GitHubClient client, GitHubSignIn signIn, JsonFileStore cache, TimeProvider clock, Func<TimeSpan> every)
    {
        (Client, SignIn, this.cache, this.clock, this.every) = (client, signIn, cache, clock, every);
        signIn.Changed += () =>
        {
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

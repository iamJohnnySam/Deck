using Deck.Core.GitHub;
using Deck.Core.Notes;

namespace Deck.App.Notes;

/// <summary>
/// Sends one note's draft. It outlives the note's window, so hiding a note while it sends changes nothing.
/// The draft is always read from and compared with the store, never with what a window last showed.
/// </summary>
public sealed class IssueSender(GitHubFeeds feeds, string noteId)
{
    public bool IsSending { get; private set; }
    public string Error { get; private set; } = "";
    public GitHubProblem? Problem { get; private set; }

    /// <summary>Good news, such as the number of the issue just added.</summary>
    public string Notice { get; private set; } = "";

    public event Action? Changed;

    /// <summary>Raised when the issue may have been added, so that the list can be looked at.</summary>
    public event Action? BecameUnclear;

    public async Task SendAsync(NoteStore store, GitHubFeed feed)
    {
        if (IsSending || store.Find(noteId) is not { } note)
            return;
        var draft = note.Draft ?? new();
        if (string.IsNullOrWhiteSpace(draft.Title))
        {
            Show("Give the issue a title.");
            return;
        }

        IsSending = true;
        Show("");
        try
        {
            // On disk before it is sent, because Deck may be ended before the answer comes.
            Mark(store, feeds.Now);
            store.Flush();
            var made = await feed.AddAsync(draft.Title, draft.Body, draft.Labels);
            // Anything typed since it was sent is not in the issue, so it stays.
            var isAllSent = draft.SameText(store.Find(noteId)?.Draft);
            store.Update(noteId, n => n with { Draft = isAllSent ? null : n.Draft is { } left ? left with { SentAt = null } : null });
            var hasLostLabels = draft.Labels.Except(made.Labels.Select(l => l.Name), StringComparer.OrdinalIgnoreCase).Any();
            Notice = $"Added as #{made.Number}{(hasLostLabels ? ", but without its labels. Your sign-in cannot set them." : ".")}";
        }
        catch (GitHubException e) when (e.Problem == GitHubProblem.Unclear)
        {
            await feed.LookAgainAsync();
            Show(feed.Problem is null ? e.Message : $"{e.Message} The list could not be updated since.", e.Problem);
            BecameUnclear?.Invoke();
        }
        catch (GitHubException e)
        {
            // This one surely failed, but an earlier one may not have.
            Mark(store, draft.SentAt);
            Show(e.RetryAt is { } at ? $"{e.Message} Try again at {at.ToLocalTime():t}." : e.Message, e.Problem);
        }
        finally
        {
            IsSending = false;
            Changed?.Invoke();
        }
    }

    public void Clear()
    {
        if (Error.Length > 0 || Notice.Length > 0)
            Show("");
    }

    private void Mark(NoteStore store, DateTimeOffset? at) =>
        store.Update(noteId, n => n.Draft is null ? n : n with { Draft = n.Draft with { SentAt = at } });

    private void Show(string error, GitHubProblem? problem = null)
    {
        (Error, Problem, Notice) = (error, problem, "");
        Changed?.Invoke();
    }
}

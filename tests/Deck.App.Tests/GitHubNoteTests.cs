using System.Net;
using System.Net.Http;
using Deck.App.Notes;
using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.GitHub;
using Deck.Core.Notes;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class GitHubNoteTests : IDisposable
{
    /// <summary>Answers when told to, so that a test can act while a request is on its way.</summary>
    private sealed class Server : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => Json("[]");
        public TaskCompletionSource? Hold { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add($"{request.Method} {request.RequestUri!.AbsolutePath} {request.Headers.Authorization}".TrimEnd());
            var answer = Answer;
            if (Hold is { } hold)
                await hold.Task.WaitAsync(ct);
            return answer(request);
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body) { Headers = { ContentType = new("application/json") } } };
    private static string Issue(int number, string title, string url = "https://github.com/o/r/issues/1", string labels = "") =>
        $$"""{ "number": {{number}}, "title": "{{title}}", "html_url": "{{url}}", "labels": [{{labels}}] }""";

    private readonly TempFolder folder = new();
    private readonly ManualClock clock = new();
    private readonly Server server = new();
    private readonly List<string> opened = [];
    private readonly NoteStore store;
    private readonly AppSettings settings;
    private readonly GitHubSignIn signIn;
    private string? cliToken = "cli-token";
    private readonly List<GitHubNoteViewModel> closed = [];
    private int cliRuns;
    private GitHubFeeds feeds;

    public GitHubNoteTests()
    {
        var files = new JsonFileStore(folder["data"], clock);
        store = new(files, new(folder["data"], folder["baseline"], clock, files), folder["data"], clock);
        settings = new(new("notes", "Notes", AppKind.BuiltIn, "", [], GitHubSignIn.Definitions(withBrowser: false)), files, new JsonFileStore(folder["local"], clock), new FakeSecrets());
        signIn = new(settings, _ => { cliRuns++; return Task.FromResult<string?>(cliToken); });
        feeds = NewFeeds();
    }

    public void Dispose() => folder.Dispose();

    private GitHubFeeds NewFeeds() => new(new(new HttpClient(server), signIn.TokenAsync, clock), signIn, folder["cache"], clock,
        () => TimeSpan.FromMinutes(settings.Get<double>("refresh")));

    private GitHubNoteViewModel Open(string? repository = "o/r", string? id = null)
    {
        id ??= store.Create(NoteKind.GitHub, "Grey").Id;
        if (repository is not null)
            store.Update(id, n => n with { Repository = repository });
        var note = new NoteViewModel(store, id, clock);
        note.GitHub = new(note, feeds, opened.Add);
        // As in the app, a note that was closed hears of nothing more.
        store.Changed += _ =>
        {
            if (!closed.Contains(note.GitHub))
                note.Refresh();
        };
        return note.GitHub;
    }

    private void Close(GitHubNoteViewModel note)
    {
        closed.Add(note);
        note.Dispose();
    }

    private int Count(string start) => server.Requests.Count(r => r.StartsWith(start));

    /// <summary>A note whose new issue is on its way until the hold is let go.</summary>
    private (GitHubNoteViewModel Note, TaskCompletionSource Hold) Sending(HttpStatusCode status)
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        note.DraftTitle = "Idea";
        server.Answer = r => r.Method == HttpMethod.Post ? Json(Issue(7, "Idea"), status) : Json("[]");
        var hold = server.Hold = new();
        note.SendCommand.Execute(null);
        Until(() => Count("POST") == 1);
        server.Hold = null;
        return (note, hold);
    }

    private void Choose(string key, object value) => Assert.True(settings.TrySet(key, SettingDefinition.Json(value), out var error), error);

    // Continuations run on the pool in tests, so give them a moment.
    private static void Until(Func<bool> done) => Assert.True(SpinWait.SpinUntil(done, 5000));

    private void Loaded(GitHubNoteViewModel note) => Until(() => !note.IsBusy);

    [Fact]
    public void A_repository_is_chosen_and_its_issues_are_shown()
    {
        server.Answer = _ => Json($"[{Issue(2, "Second")}, {Issue(1, "First")}]");
        var note = Open(null);
        Assert.False(note.HasRepository);
        note.RepositoryText = "nonsense";
        note.ShowIssuesCommand.Execute(null);
        Assert.NotEqual("", note.RepositoryError);
        Assert.Empty(server.Requests);
        note.RepositoryText = "https://github.com/o/r";
        note.ShowIssuesCommand.Execute(null);
        Loaded(note);
        Assert.True(note.HasRepository);
        Assert.Equal(["Second", "First"], note.Issues.Select(i => i.Title));
        Assert.Equal("2 open issues, updated just now", note.Status);
        Assert.Equal("o/r", store.Live.Single().Repository);
    }

    [Fact]
    public void Issues_refresh_at_the_chosen_time_and_two_notes_share_one_request()
    {
        Choose("refresh", 10);
        var one = Open();
        var two = Open();
        Loaded(one);
        Loaded(two);
        Assert.Single(server.Requests);
        clock.Now = clock.Now.AddMinutes(9);
        one.Tick();
        Assert.Single(server.Requests);
        Assert.Equal("No open issues, updated 9 minutes ago", one.Status);
        clock.Now = clock.Now.AddMinutes(1);
        one.Tick();
        two.Tick();
        Loaded(one);
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public void Offline_shows_the_saved_issues_with_their_age()
    {
        server.Answer = _ => Json($"[{Issue(1, "Saved")}]");
        Loaded(Open());
        clock.Now = clock.Now.AddHours(3);
        feeds = NewFeeds();
        server.Answer = _ => throw new HttpRequestException();
        var note = Open();
        Assert.Equal("Saved", note.Issues.Single().Title);
        Loaded(note);
        Assert.Equal("Saved", note.Issues.Single().Title);
        Assert.Contains("could not be reached", note.Status);
        Assert.Contains("3 hours ago", note.Status);
        clock.Now = clock.Now.AddMinutes(1);
        server.Answer = _ => Json("[]");
        note.Tick();
        Loaded(note);
        Assert.Empty(note.Issues);
    }

    [Fact]
    public void A_used_up_limit_is_not_pressed()
    {
        server.Answer = _ =>
        {
            var answer = Json("{}", HttpStatusCode.TooManyRequests);
            answer.Headers.Add("Retry-After", "1800");
            return answer;
        };
        var note = Open();
        Loaded(note);
        clock.Now = clock.Now.AddMinutes(20);
        note.Tick();
        note.RefreshCommand.Execute(null);
        Assert.Single(server.Requests);
        clock.Now = clock.Now.AddMinutes(11);
        note.Tick();
        Loaded(note);
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public void An_issue_is_added_and_the_draft_is_cleared()
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        note.IsWriting = true;
        note.DraftTitle = "Idea";
        note.DraftBody = "Details";
        Assert.Equal("Idea", store.Live.Single().Draft!.Title);
        server.Answer = _ => Json(Issue(7, "Idea"), HttpStatusCode.Created);
        note.SendCommand.Execute(null);
        Until(() => !note.IsSending);
        Assert.Contains("#7", note.Notice);
        Assert.Equal("Idea", note.Issues.Single().Title);
        Assert.Null(store.Live.Single().Draft);
        Assert.Equal(("", "", false), (note.DraftTitle, note.DraftBody, note.IsWriting));
    }

    [Fact]
    public void A_draft_that_could_not_be_sent_is_kept_with_the_reason()
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        note.IsWriting = true;
        note.SendCommand.Execute(null);
        Assert.NotEqual("", note.SendError);
        note.DraftTitle = "Idea";
        server.Answer = _ => Json("{}", HttpStatusCode.Forbidden);
        note.SendCommand.Execute(null);
        Until(() => !note.IsSending);
        Assert.Contains("not allowed", note.SendError);
        Assert.True(note.IsWriting);
        store.Flush();
        Assert.Contains("Idea", folder.Read($"data/notes/{store.Live.Single().Id}.json"));
        var again = Open(null, store.Live.Single().Id);
        Assert.Equal(("Idea", true), (again.DraftTitle, again.HasDraft));
    }

    [Fact]
    public void A_send_that_may_have_worked_keeps_the_draft_and_looks_again()
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        note.DraftTitle = "Idea";
        server.Answer = r => r.Method == HttpMethod.Post ? Json("", HttpStatusCode.BadGateway) : Json($"[{Issue(8, "Idea")}]");
        note.SendCommand.Execute(null);
        Until(() => !note.IsSending && !note.IsBusy);
        Assert.Contains("may or may not", note.SendError);
        Assert.Equal("Idea", note.DraftTitle);
        Assert.Equal(8, note.Issues.Single().Number);
    }

    [Fact]
    public void Typing_after_sending_is_not_thrown_away()
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        note.DraftTitle = "Idea";
        server.Answer = _ => Json(Issue(7, "Idea"), HttpStatusCode.Created);
        server.Hold = new();
        note.SendCommand.Execute(null);
        Until(() => server.Requests.Any(r => r.StartsWith("POST")));
        note.DraftBody = "typed meanwhile";
        server.Hold.SetResult();
        Until(() => !note.IsSending);
        Assert.Equal("typed meanwhile", note.DraftBody);
    }

    [Fact]
    public void Labels_can_be_chosen_and_missing_ones_are_mentioned()
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        server.Answer = r => r.RequestUri!.AbsolutePath.EndsWith("/labels") ? Json("""[{ "name": "bug", "color": "ff0000" }, { "name": "idea", "color": "00ff00" }]""") : Json(Issue(7, "x"), HttpStatusCode.Created);
        note.IsWriting = true;
        Until(() => note.Labels.Count == 2);
        note.Labels[1].IsOn = true;
        Assert.Equal(["idea"], store.Live.Single().Draft!.Labels);
        note.DraftTitle = "x";
        note.SendCommand.Execute(null);
        Until(() => !note.IsSending);
        Assert.Contains("without its labels", note.Notice);
    }

    [Fact]
    public void Nothing_is_signed_in_until_the_user_chooses_it()
    {
        Loaded(Open());
        Assert.Equal(0, cliRuns);
        Assert.Equal("GET /repos/o/r/issues", server.Requests.Single());
    }

    [Fact]
    public void Changing_the_sign_in_asks_again_and_ignores_the_old_answer()
    {
        server.Hold = new();
        server.Answer = _ => Json("{}", HttpStatusCode.NotFound);
        var note = Open();
        var old = server.Hold;
        server.Hold = null;
        server.Answer = _ => Json($"[{Issue(1, "Private")}]");
        Choose("signIn", "GitHub CLI");
        old.TrySetResult();
        Until(() => note.Issues.Count == 1);
        Loaded(note);
        Assert.Equal("Private", note.Issues.Single().Title);
        Assert.Contains("Bearer cli-token", server.Requests[^1]);
    }

    [Fact]
    public void A_pasted_token_is_used_and_kept_only_in_the_secret_store()
    {
        Assert.True(settings.TrySetSecret("token", " pasted-token\r\n", out _));
        Assert.Equal("Token", settings.Get<string>("signIn"));
        Loaded(Open());
        Assert.EndsWith("Bearer pasted-token", server.Requests.Single());
        foreach (var file in Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain("pasted-token", File.ReadAllText(file));
        settings.Reset();
        Assert.Equal("None", settings.Get<string>("signIn"));
    }

    [Fact]
    public void A_command_line_sign_in_that_is_missing_or_old_is_explained_and_read_again()
    {
        Choose("signIn", "GitHub CLI");
        cliToken = null;
        var note = Open();
        Loaded(note);
        Assert.Contains("gh auth login", note.Status);
        cliToken = "old";
        server.Answer = _ => Json("{}", HttpStatusCode.Unauthorized);
        note.RefreshCommand.Execute(null);
        Loaded(note);
        cliToken = "new";
        server.Answer = _ => Json("[]");
        note.RefreshCommand.Execute(null);
        Loaded(note);
        Assert.EndsWith("Bearer new", server.Requests[^1]);
    }

    [Fact]
    public void Only_addresses_on_github_are_opened()
    {
        server.Answer = _ => Json($"[{Issue(1, "good")}, {Issue(2, "bad", "file:///C:/Windows/System32/calc.exe")}, {Issue(3, "worse", "https://github.com.example.com/x")}]");
        var note = Open();
        Loaded(note);
        foreach (var issue in note.Issues)
            note.OpenCommand.Execute(issue);
        Assert.Equal(["https://github.com/o/r/issues/1"], opened);
    }

    [Fact]
    public void A_way_to_fix_the_problem_is_offered_next_to_it()
    {
        var note = Open();
        Loaded(note);
        Assert.Equal((false, false), (note.IsSignInOffered, note.IsChangeOffered));
        note.DraftTitle = "x";
        note.SendCommand.Execute(null);
        Until(() => !note.IsSending);
        Assert.Equal((true, false), (note.IsSignInOffered, note.IsChangeOffered));
        note.DraftTitle = "y";
        Assert.False(note.IsSignInOffered);
        server.Answer = _ => Json("{}", HttpStatusCode.NotFound);
        note.RefreshCommand.Execute(null);
        Loaded(note);
        Assert.Equal((true, true), (note.IsSignInOffered, note.IsChangeOffered));
        server.Answer = _ => throw new HttpRequestException();
        note.RefreshCommand.Execute(null);
        Loaded(note);
        Assert.Equal((false, false), (note.IsSignInOffered, note.IsChangeOffered));
    }

    [Fact]
    public void Hiding_a_note_while_it_sends_cannot_send_twice()
    {
        var (note, hold) = Sending(HttpStatusCode.Created);
        Close(note);
        var again = Open(null, store.Live.Single().Id);
        Assert.True(again.IsSending);
        again.SendCommand.Execute(null);
        again.DraftBody = "typed after reopening";
        hold.SetResult();
        Until(() => !again.IsSending);
        Assert.Equal(1, Count("POST"));
        Assert.Contains("#7", again.Notice);
        Assert.Equal("typed after reopening", store.Live.Single().Draft!.Body);
    }

    [Fact]
    public void An_unclear_send_is_still_mentioned_after_reopening_and_after_a_restart()
    {
        var (note, hold) = Sending(HttpStatusCode.BadGateway);
        Close(note);
        // Deck may be ended before an answer comes, so the mark is on disk already.
        Assert.Contains("sentAt", folder.Read($"data/notes/{store.Live.Single().Id}.json"));
        hold.SetResult();
        var id = store.Live.Single().Id;
        var again = Open(null, id);
        Until(() => !again.IsSending && !again.IsBusy);
        Assert.Contains("may or may not", again.SendError);
        feeds = NewFeeds();
        var restarted = Open(null, id);
        Assert.Contains("may already", restarted.SendError);
        restarted.DraftBody = "more";
        Assert.Contains("may already", restarted.SendError);
    }

    [Fact]
    public void A_send_that_surely_failed_leaves_no_warning_behind()
    {
        var (note, hold) = Sending(HttpStatusCode.Forbidden);
        hold.SetResult();
        Until(() => !note.IsSending);
        note.DraftBody = "more";
        Assert.Equal("", note.SendError);
    }

    [Fact]
    public void After_an_unclear_send_the_list_is_read_again_even_if_it_was_being_read()
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        note.IsWriting = true;
        note.DraftTitle = "Idea";
        var slow = server.Hold = new();
        note.RefreshCommand.Execute(null);
        Until(() => Count("GET /repos/o/r/issues") == 2);
        server.Hold = null;
        server.Answer = r => r.Method == HttpMethod.Post ? Json("", HttpStatusCode.BadGateway) : Json($"[{Issue(8, "Idea")}]");
        note.SendCommand.Execute(null);
        Until(() => !note.IsSending && !note.IsBusy);
        slow.TrySetResult();
        Assert.Equal(8, note.Issues.Single().Number);
        Assert.False(note.IsWriting);
    }

    [Fact]
    public void An_unclear_send_says_when_the_list_is_old()
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        note.DraftTitle = "Idea";
        server.Answer = r => r.Method == HttpMethod.Post ? Json("", HttpStatusCode.BadGateway) : throw new HttpRequestException();
        note.SendCommand.Execute(null);
        Until(() => !note.IsSending && !note.IsBusy);
        Assert.Contains("could not be updated", note.SendError);
    }

    [Fact]
    public void A_change_that_is_not_in_the_draft_does_not_keep_a_sent_draft()
    {
        var (note, hold) = Sending(HttpStatusCode.Created);
        store.Update(store.Live.Single().Id, n => n with { Colour = "Pink", Draft = n.Draft! with { Labels = [] } });
        hold.SetResult();
        Until(() => !note.IsSending);
        Assert.Null(store.Live.Single().Draft);
    }

    [Fact]
    public void An_added_issue_is_not_lost_to_a_refresh_that_began_before_it()
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        note.DraftTitle = "Idea";
        server.Answer = _ => Json("[]");
        var slow = server.Hold = new();
        note.RefreshCommand.Execute(null);
        Until(() => Count("GET /repos/o/r/issues") == 2);
        server.Hold = null;
        server.Answer = _ => Json(Issue(7, "Idea"), HttpStatusCode.Created);
        note.SendCommand.Execute(null);
        Until(() => !note.IsSending);
        slow.TrySetResult();
        Loaded(note);
        Assert.Equal(7, note.Issues.Single().Number);
    }

    [Fact]
    public void A_limit_met_while_sending_also_stops_the_refreshes_and_says_when()
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        note.DraftTitle = "Idea";
        server.Answer = _ =>
        {
            var answer = Json("{}", HttpStatusCode.Forbidden);
            answer.Headers.Add("Retry-After", "1800");
            return answer;
        };
        note.SendCommand.Execute(null);
        Until(() => !note.IsSending);
        Assert.Contains("again at", note.SendError);
        var before = server.Requests.Count;
        clock.Now = clock.Now.AddMinutes(20);
        note.Tick();
        Assert.Equal(before, server.Requests.Count);
    }

    [Fact]
    public void Changing_the_repository_can_be_cancelled_and_keeps_the_old_one_until_then()
    {
        var note = Open();
        Loaded(note);
        note.ChangeRepositoryCommand.Execute(null);
        Assert.Equal((true, false, "o/r"), (note.IsChoosing, note.HasRepository, note.RepositoryText));
        Assert.Equal("o/r", store.Live.Single().Repository);
        note.CancelChangeCommand.Execute(null);
        Assert.True(note.HasRepository);
        note.ChangeRepositoryCommand.Execute(null);
        note.RepositoryText = "o/new";
        note.ShowIssuesCommand.Execute(null);
        Assert.Equal((true, "o/new"), (note.HasRepository, store.Live.Single().Repository));
    }

    [Fact]
    public void Labels_are_read_again_after_a_failure_and_follow_the_draft()
    {
        Choose("signIn", "GitHub CLI");
        var note = Open();
        Loaded(note);
        store.Update(store.Live.Single().Id, n => n with { Draft = new() { Title = "x", Labels = ["bug"] } });
        server.Answer = _ => Json("{}", HttpStatusCode.NotFound);
        note.IsWriting = true;
        Until(() => note.Labels.Count == 1);
        note.IsWriting = false;
        server.Answer = r => r.RequestUri!.AbsolutePath.EndsWith("/labels") ? Json("""[{ "name": "bug", "color": "ff0000" }, { "name": "idea", "color": "00ff00" }]""") : Json("[]");
        note.IsWriting = true;
        Until(() => note.Labels.Count == 2);
        Assert.True(note.Labels[0].IsOn);
        store.Update(store.Live.Single().Id, n => n with { Draft = null });
        Assert.DoesNotContain(note.Labels, l => l.IsOn);
    }

    [Fact]
    public void Signing_out_removes_what_only_the_sign_in_could_see()
    {
        Choose("signIn", "GitHub CLI");
        server.Answer = _ => Json($"[{Issue(1, "Private")}]");
        var note = Open();
        Loaded(note);
        server.Answer = _ => Json("{}", HttpStatusCode.NotFound);
        Choose("signIn", "None");
        Loaded(note);
        Assert.Empty(note.Issues);
        foreach (var file in Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain("Private", File.ReadAllText(file));
    }

    [Fact]
    public void Settings_that_did_not_change_ask_nothing()
    {
        Loaded(Open());
        settings.Reload();
        Assert.Single(server.Requests);
    }

    [Fact]
    public void Repositories_with_similar_names_do_not_share_saved_issues()
    {
        server.Answer = _ => Json($"[{Issue(1, "Mine")}]");
        Loaded(Open("a/b--c"));
        server.Answer = _ => throw new HttpRequestException();
        var other = Open("a--b/c");
        Loaded(other);
        Assert.Empty(other.Issues);
    }

    [Fact]
    public void A_refresh_without_news_leaves_the_list_alone()
    {
        server.Answer = _ => Json($"[{Issue(1, "Same", labels: "{ \"name\": \"bug\", \"color\": \"ff0000\" }")}]");
        var note = Open();
        Loaded(note);
        var before = note.Issues;
        note.RefreshCommand.Execute(null);
        Loaded(note);
        Assert.Equal(2, server.Requests.Count);
        Assert.Same(before, note.Issues);
    }

    [Fact]
    public void Another_pc_changing_the_repository_changes_the_issues()
    {
        var note = Open();
        Loaded(note);
        server.Answer = _ => Json($"[{Issue(4, "Other")}]");
        store.Update(store.Live.Single().Id, n => n with { Repository = "o/other" });
        Loaded(note);
        Assert.Equal("Other", note.Issues.Single().Title);
    }
}

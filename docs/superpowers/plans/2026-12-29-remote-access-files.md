# Remote access, step 1 (files) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Deck module that lets one PC browse the folders another PC shares and pull or push files, over WebRTC, with GitHub issues to introduce the PCs and a TURN service (for example ExpressTURN's free plan) as the relay.

**Architecture:** The module `modules/remote-access` holds plain C# parts that are tested on their own: a sealed envelope keyed by the passphrase, the shared-folder guard, a file protocol over a text channel, the GitHub mailbox and the relay settings. A hidden WebView2 runs a small page with one `RTCPeerConnection` and one data channel; C# talks to it with web messages. `Connection` ties these together and `RemoteAccess` is the Deck app with its panel and window.

**Tech Stack:** .NET 10 WPF (UI in code), WebView2 (already in Deck), `System.Security.Cryptography` (AesGcm, Rfc2898DeriveBytes, SHA256), `HttpClient`, xUnit v3.

**Spec:** `docs/superpowers/specs/2026-12-29-remote-access-design.md` (step 1 only).

## Global Constraints

- No new NuGet packages anywhere.
- Module UI is built in code, no XAML (pack URIs are unreliable in a module's load context).
- Deck's repository is public: no names of people, companies or places in code, tests or docs.
- Nothing runs while **Accept connections** is off and no window is connecting; while on, GitHub is polled once every 5 seconds.
- Secrets (`passphrase`, `github-token`, `turn-password`) are `secret` settings, read with `AppSettings.GetSecret`, never logged, never put in an exception message.
- Every commit ends with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; push the branch after each task.
- Build: `dotnet build Deck.slnx -c Release`, 0 warnings (warnings are errors). Module tests: `dotnet test --project tests/Deck.Modules.Tests -c Release`.

## Review Focus

1. A path from the other PC that climbs out with `..`, is absolute, names a drive, uses `\\?\`, or reaches outside through a junction or symbolic link inside a shared folder: refused, logged, nothing read or written.
2. A replayed, altered, too-old or wrong-passphrase message on the GitHub issue (anyone with access to the repository can post): ignored without an error the user sees.
3. A pull cut off half way (link drops, Cancel, hash mismatch): no file with the final name is left, only the part file is removed, and an existing file of that name is never overwritten without the user choosing it.
4. GitHub refusing (bad token, rate limit, offline): the panel says which one and what to check, and polling keeps going at the same pace rather than failing for good.
5. Two shared folders with the same last name (`C:\a\Docs`, `D:\Docs`): both reachable under distinct top-level names.

---

### Task 1: The module's shell and settings

**Files:**
- Create: `modules/remote-access/RemoteAccess.csproj` (like `modules/meeting-minutes/MeetingMinutes.csproj`; AssemblyName `RemoteAccess`, RootNamespace `Deck.Modules.RemoteAccess`), `modules/remote-access/deck.json`, `modules/remote-access/RemoteAccess.cs`
- Modify: `Deck.slnx` (add the project), `tests/Deck.Modules.Tests/Deck.Modules.Tests.csproj` (deck.json link and project reference, as for meeting-minutes), `src/Deck.App/App.xaml.cs:303` (offer the Log too: `[toolServices, log]`, using the app's existing `Log` instance)
- Test: `tests/Deck.Modules.Tests/RemoteAccessManifestTests.cs`

**Interfaces:**
- Produces: `public sealed class RemoteAccess(AppDescriptor descriptor, ToolServices services, Log log) : ObservableObject, IDeckApp, IRunningApp` with `Descriptor` (Icon `"\uE8AF"`), `IsRunning` (true while accepting), `CreatePanel` returning a placeholder `TextBlock` for now, `Invoke` doing nothing. `AppSettings Settings` from `services.Settings(descriptor)` in the constructor.
- `deck.json`: id `remote-access`, name `Remote access`, version `1.0.0`, type `module`, entry `RemoteAccess.dll`, settings in this order:

| key | type | label | default | local |
|---|---|---|---|---|
| `accept` | toggle | Accept connections | false | true |
| `name` | text | This PC's name (empty for the computer name) | "" | true |
| `passphrase` | secret | Passphrase, the same on both PCs | – | – |
| `github-token` | secret | GitHub token with Issues read and write | – | – |
| `repository` | text | Private GitHub repository, owner/name | "" | false |
| `turn-url` | text | TURN server, for example turn:relay1.expressturn.com:3478 (only on the PC you connect from) | "" | false |
| `turn-username` | text | TURN user name | "" | false |
| `turn-password` | secret | TURN password | – | – |
| `shared` | text | Folders to share, separated by ; (empty shares nothing) | "" | true |
| `allow-push` | toggle | Let the other PC put files in shared folders | false | true |

- [ ] **Step 1: Write the failing test** `Remote_access_declares_its_settings`: `ModuleDescriptor.Of("remote-access")` has exactly the keys above in that order; `passphrase`, `github-token` and `turn-password` have `SettingType.Secret`; `accept` and `allow-push` default to false.
- [ ] **Step 2: Run it.** `dotnet test --project tests/Deck.Modules.Tests -c Release --filter-class "*RemoteAccessManifestTests"`. Expected: FAIL, no `modules/remote-access/deck.json`.
- [ ] **Step 3: Add the files above.** Run `build/record-build.ps1` (no arguments) so `modules/builds.json` gains `remote-access` 1.0.0.
- [ ] **Step 4: Run it again, then the whole build.** Expected: PASS; build 0 warnings; `BuildsListTests` still pass.
- [ ] **Step 5: Commit** "Add the remote access module's shell and settings", push.

### Task 2: The sealed envelope

**Files:** Create `modules/remote-access/Envelope.cs`. Test `tests/Deck.Modules.Tests/EnvelopeTests.cs`.

**Interfaces:**
- Produces: `public sealed record Letter(string Id, DateTimeOffset At, string Kind, string Body);`
- `public sealed class Envelope(string passphrase, string repository, TimeProvider clock)` with `string Seal(string kind, string body)` and `Letter? Open(string text)`.
- Key: `Rfc2898DeriveBytes.Pbkdf2(passphrase, UTF8(repository.ToLowerInvariant()), 600_000, SHA256, 32)`, computed once per instance. Seal: JSON `{id: 16 random bytes hex, at, kind, body}` encrypted with `AesGcm` (12-byte random nonce, 16-byte tag), text is `"deck1:" + base64(nonce + cipher + tag)`.
- `Open` returns null when: no `deck1:` prefix, bad base64, tag fails, `At` more than 2 minutes before or after now, or the same `Id` was opened before by this instance.

- [ ] **Step 1: Write the failing tests:** `A_sealed_letter_opens_with_the_same_passphrase` (kind and body round-trip); `Another_passphrase_cannot_open_it`; `Another_repository_cannot_open_it`; `An_altered_letter_is_ignored` (flip one base64 character in the middle); `A_letter_opened_once_is_ignored_the_second_time`; `A_letter_older_than_two_minutes_is_ignored` (FakeTimeProvider from `TestSupport`/`Fakes`, advance 2 min 1 s); `Text_that_is_not_a_letter_is_ignored` ("hello", "deck1:%%%").
- [ ] **Step 2: Run them.** Expected: FAIL to build, no `Envelope`.
- [ ] **Step 3: Implement `Envelope`.**
- [ ] **Step 4: Run them.** Expected: PASS.
- [ ] **Step 5: Commit** "Seal the remote access messages with the passphrase", push.

### Task 3: The shared folders

**Files:** Create `modules/remote-access/SharedFolders.cs`. Test `tests/Deck.Modules.Tests/SharedFoldersTests.cs`.

**Interfaces:**
- Produces: `public sealed record Entry(string Name, bool IsFolder, long Size, DateTimeOffset Changed);`
- `public sealed class SharedFolders` with `static SharedFolders Parse(string setting)` (split on `;`, trim, drop empty and missing folders, full paths), `IReadOnlyList<string> Tops` (the top-level names), `string? Resolve(string path)` and `IReadOnlyList<Entry> List(string path)`.
- A path is `/`-separated and starts with a top-level name, e.g. `Docs/plans/a.pdf`; `""` is the top. Top-level names are the folder's own name; a repeat gets ` (2)`, ` (3)` in setting order.
- `Resolve` returns the full path, or null when: any part is `..`, `.`, empty, contains `\`, `:`, or starts with `\\?\`; the top-level name is unknown; or the full path, after `Path.GetFullPath` and resolving every link along it (`FileSystemInfo.ResolveLinkTarget(true)` on each existing part), is not inside the shared folder's own resolved full path.
- `List("")` gives the tops as folders; `List` of a file or an unresolvable path throws `RemoteException("That folder is not shared.")` (`public sealed class RemoteException(string message) : Exception(message)`, in this file).

- [ ] **Step 1: Write the failing tests** (in a temp folder per test): `Tops_are_the_folder_names` and `Two_folders_with_one_name_get_distinct_tops` (Review Focus 5); `A_file_inside_resolves`; `[Theory] Paths_that_climb_out_are_refused` with `"Docs/../x"`, `"Docs/./a"`, `"Docs//a"`, `"Docs\\a"`, `"C:/Windows"`, `"\\\\?\\C:\\"`, `"Unknown/a"`; `A_junction_to_outside_is_refused` (make a junction with `Directory.CreateSymbolicLink` falling back to `mklink /J` via `cmd` when symbolic links need admin; skip with `Assert.Skip` only if both fail); `Listing_the_top_shows_the_shared_folders`; `Listing_a_folder_shows_names_sizes_and_times`; `An_empty_setting_shares_nothing`.
- [ ] **Step 2: Run them.** Expected: FAIL to build.
- [ ] **Step 3: Implement `SharedFolders`.**
- [ ] **Step 4: Run them.** Expected: PASS.
- [ ] **Step 5: Commit** "Let remote access share only the folders it is given", push.

### Task 4: The file protocol

**Files:** Create `modules/remote-access/FileServer.cs`, `modules/remote-access/FileClient.cs`, `modules/remote-access/IChannel.cs`. Test `tests/Deck.Modules.Tests/FileTransferTests.cs` (with an in-memory channel pair in the test file).

**Interfaces:**
- Consumes: `SharedFolders`, `Entry`, `RemoteException` (Task 3); `Log` (Deck).
- Produces: `public interface IChannel { Task SendAsync(string json); event Action<string>? Received; }`
- `public sealed class FileServer(SharedFolders folders, bool allowPush, IChannel channel, Log? log)`: answers requests on the channel until disposed (`IDisposable` unhooks `Received`).
- `public sealed class FileClient(IChannel channel)`: `Task<IReadOnlyList<Entry>> ListAsync(string path, CancellationToken ct)`, `Task PullAsync(string path, string toFile, IProgress<long>? progress, CancellationToken ct)`, `Task PushAsync(string fromFile, string toPath, IProgress<long>? progress, CancellationToken ct)`. A refusal from the other side throws `RemoteException` with the other side's message.
- Wire format (JSON text messages, one per `SendAsync`): `{"id":n,"op":"list","path":...}` → `{"id":n,"entries":[...]}`; `{"id":n,"op":"get","path":...}` → `{"id":n,"size":s}`, then `{"id":n,"chunk":base64}` of 65,536 bytes each (last one shorter), then `{"id":n,"sha256":hex}`; `{"id":n,"op":"put","path":...,"size":s}` → `{"id":n,"ready":true}`, the client sends the same chunk and sha256 messages; `{"id":n,"op":"cancel"}`; any failure `{"id":n,"error":message}`.
- Pull writes `toFile + ".part"`, checks the SHA-256, then `File.Move(part, toFile, overwrite: false)`; on cancel, error or mismatch it deletes the part file and throws (`OperationCanceledException` or `RemoteException("The file arrived damaged.")`). Push on the server side does the same in the shared folder.
- Refusals: path that does not resolve → `"That is not shared."`; push while `allowPush` is false → `"This PC does not take files."`; a server refusal is written with `log?.Error("Remote access refused " + op + " " + path)`.

- [ ] **Step 1: Write the failing tests:** `Listing_shows_the_other_PCs_folder`; `A_pulled_file_matches` (a 200,000-byte random file, so 4 chunks; progress reports reach 200,000); `A_pull_of_a_path_outside_is_refused_and_logged` (Review Focus 1; the `Log` writes into a temp folder, read its file); `A_damaged_pull_leaves_no_file` (channel that flips a byte in one chunk, Review Focus 3); `A_cancelled_pull_leaves_no_file` (cancel after the first chunk); `A_pull_never_overwrites_an_existing_file` (Review Focus 3: `toFile` exists, pull throws `IOException`, the existing file is unchanged, no part file left); `Push_is_refused_unless_allowed`; `A_pushed_file_arrives_when_allowed`.
- [ ] **Step 2: Run them.** Expected: FAIL to build.
- [ ] **Step 3: Implement the three files.**
- [ ] **Step 4: Run them.** Expected: PASS.
- [ ] **Step 5: Commit** "Move files over a remote access channel", push.

### Task 5: The GitHub mailbox and the relay settings

**Files:** Create `modules/remote-access/Mailbox.cs`, `modules/remote-access/IceServers.cs`. Test `tests/Deck.Modules.Tests/MailboxTests.cs`, `tests/Deck.Modules.Tests/IceServersTests.cs` (with a fake `HttpMessageHandler` that records requests and returns set answers).

**Interfaces:**
- Consumes: `RepositoryName` (`Deck.Core.GitHub`), `RemoteException` (Task 3).
- Produces: `public sealed class Mailbox(HttpClient http, string token, RepositoryName repository)`:
  - `Task<int> OwnIssueAsync(string name, CancellationToken ct)`: the open issue with label `deck-pc` titled `name`, else creates it with that label (create the label first when GitHub says it is missing).
  - `Task<IReadOnlyList<(int Issue, string Name)>> PcsAsync(CancellationToken ct)`: open issues labelled `deck-pc`, pull requests left out.
  - `Task<long> PostAsync(int issue, string text, CancellationToken ct)`, `Task<IReadOnlyList<(long Id, string Text)>> ReadAsync(int issue, long after, CancellationToken ct)` (comments with id greater than `after`, oldest first), `Task DeleteAsync(long comment, CancellationToken ct)`.
  - Requests go to `https://api.github.com/repos/{owner}/{name}/...` with `Authorization: Bearer {token}`, `Accept: application/vnd.github+json`, `X-GitHub-Api-Version: 2022-11-28` and a `User-Agent` of `Deck`.
  - 401 → `RemoteException("GitHub did not accept the token. Check the GitHub token in Remote access settings.")`; 404 → `"GitHub cannot find the repository, or the token cannot see it."`; 403/429 → `"GitHub asks Deck to wait. It tries again shortly."`; no network → `"Cannot reach GitHub."`. The token never appears in a message.
- `public static class IceServers` with `static string For(string? turnUrl, string? username, string? password)`: the JSON text of an `iceServers` array with `{"urls":["stun:stun.l.google.com:19302","stun:stun.cloudflare.com:3478"]}`, then, when `turnUrl` is set, `{"urls":[turnUrl],"username":...,"credential":...}`. A `turnUrl` that does not start with `turn:` or `turns:` throws `RemoteException("The TURN server must start with turn: or turns:.")`.

- [ ] **Step 1: Write the failing tests:** `Own_issue_is_found_by_title_and_label`; `Own_issue_is_made_when_missing`; `Pcs_leave_out_pull_requests_and_unlabelled_issues`; `Read_returns_only_newer_comments_oldest_first`; `Requests_carry_the_token_and_api_version`; `[Theory] GitHub_refusals_say_what_to_check` (401, 404, 403, 429; message never contains the token, Review Focus 4); `Ice_servers_without_a_relay_are_the_public_stun_servers`; `Ice_servers_carry_the_turn_server_and_its_login`; `A_relay_that_is_not_a_turn_address_is_refused`.
- [ ] **Step 2: Run them.** Expected: FAIL to build.
- [ ] **Step 3: Implement both.**
- [ ] **Step 4: Run them.** Expected: PASS.
- [ ] **Step 5: Commit** "Find the other PC through GitHub, and set up the relay", push.

### Task 6: The WebRTC peer

**Files:** Create `modules/remote-access/Peer.cs`, `modules/remote-access/peer.html` (an `EmbeddedResource` in the csproj). Test `tests/Deck.App.Tests/PeerTests.cs` or `tests/Deck.Modules.Tests/PeerTests.cs` (whichever project already runs WPF/WebView2 tests on an STA thread; the test opens no visible window).

**Interfaces:**
- Consumes: `IChannel` (Task 4).
- Produces: `public sealed class Peer : IChannel, IAsyncDisposable`:
  - `static Task<Peer> StartAsync(string browserFolder, string iceServersJson)`: makes its own `CoreWebView2Environment` in `browserFolder` (not `PanelBrowser`, whose arguments turn off WebRTC UDP), a controller on a hidden window's handle, writes `peer.html` from the resource into `browserFolder\page`, maps it with `SetVirtualHostNameToFolderMapping("peer.deck.invalid", ..., Deny-cross-origin)` and navigates to `https://peer.deck.invalid/peer.html`.
  - `Task<string> OfferAsync()` and `Task<string> AnswerAsync(string offer)` return the local description as JSON only after ICE gathering is complete (no trickle: one offer and one answer carry every candidate). `Task AcceptAsync(string answer)`.
  - `Task Opened` completes when the data channel opens; `event Action? Closed` when it closes or the connection fails.
  - `SendAsync`/`Received` carry text over the data channel (`bufferedAmount` kept under 1 MB before sending more).
- `peer.html`: plain JS, no libraries; it talks to C# only with `chrome.webview.postMessage` and the `message` event, messages `{type: "offer"|"answer"|"accept"|"send"|"opened"|"closed"|"data"|"sdp", ...}`.

- [ ] **Step 1: Write the failing test** `Two_peers_on_one_PC_open_a_channel_and_talk`: start two peers with `"[]"` as ice servers (host candidates are enough on one PC), offer → answer → accept, await `Opened` on both within 20 s, send `"ping"` one way and `"pong"` back.
- [ ] **Step 2: Run it.** Expected: FAIL to build. If WebView2 cannot start in a module's load context or in the test host, stop and report it, as the spec says.
- [ ] **Step 3: Implement `Peer` and `peer.html`.**
- [ ] **Step 4: Run it.** Expected: PASS.
- [ ] **Step 5: Commit** "Open a WebRTC data channel in a hidden WebView2", push.

### Task 7: The connection, panel and window

**Files:** Create `modules/remote-access/Connection.cs`, `modules/remote-access/RemotePanel.cs`, `modules/remote-access/RemoteWindow.cs`, `modules/remote-access/README.md`. Modify `modules/remote-access/RemoteAccess.cs`. Test `tests/Deck.Modules.Tests/ConnectionTests.cs`.

**Interfaces:**
- Consumes: everything above.
- Produces: `public sealed class Connection`, made with an `IMailboxLike` seam only if the tests need one (prefer a fake `HttpMessageHandler` behind a real `Mailbox` and a fake peer factory `Func<string, Task<IPeer>>`; an `IPeer` interface with `OfferAsync`, `AnswerAsync`, `AcceptAsync`, `Opened`, `Closed` and `IChannel` is allowed here because the tests need a fake).
  - Accepting side `Task AcceptAsync(CancellationToken ct)`: makes sure of its own issue, then every 5 s reads new comments on it; a letter of kind `offer` with body `{from: issue, name, iceServers, offer}` gets a peer, an answer posted to issue `from` as kind `answer` body `{answer}`, and a `FileServer` on the peer once open. While one connection is open, other offers are ignored. Errors set `Status` and the loop goes on.
  - Connecting side `Task<FileClient> ConnectAsync(int issue, CancellationToken ct)`: gets ice servers from `IceServers.For` with the turn settings, posts the offer, reads its own issue every 2 s for 60 s for the answer, accepts it, waits for `Opened`.
  - After the channel opens, both sides delete the comments they posted for it.
  - `string Status` and `string? ConnectedTo`, with a `Changed` event.
- `RemoteAccess`: when `accept` is on (at start and when it changes) and passphrase, GitHub token and repository are set, runs `AcceptAsync`; `IsRunning` is true while it runs. Missing settings set `Status` to `"Set the passphrase, GitHub token and repository in Remote access settings."`. The browser folder is `Path.Combine(Path.GetTempPath(), "Deck remote access", <random>)`, deleted on dispose.
- `RemotePanel`: the **Accept connections** switch (writes `accept`), the status line (`"Off"`, `"Waiting for connections"`, `"Connected to {name}"` or the error), and **Connect...**.
- `RemoteWindow`: the other PCs (from `PcsAsync`, leaving out this PC), **Connect**, then a file list with **Up**, **Pull** and **Push...**, a destination folder defaulting to `Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")`, and a transfer list with progress and **Cancel**. A pull onto an existing name asks before replacing (Review Focus 3).
- `README.md`: for a person: make a private GitHub repository; make a fine-grained token for only that repository with Issues read and write; make a free account with a TURN service such as ExpressTURN (1,000 GB a month) and copy its server, user name and password into the PC you connect from; fill in the other settings on both PCs; the direct link is tried first and the relay only used when it fails.

- [ ] **Step 1: Write the failing tests** (fake peers, fake HTTP, FakeTimeProvider): `An_offer_from_the_other_PC_gets_an_answer_on_its_issue`; `A_letter_with_the_wrong_passphrase_is_ignored` (Review Focus 2: no answer posted, no peer made); `A_second_offer_while_connected_is_ignored`; `Connecting_posts_an_offer_with_the_relay_and_uses_the_answer` (the offer's `iceServers` holds the TURN server); `Comments_are_deleted_once_the_channel_opens`; `A_GitHub_refusal_shows_in_status_and_polling_goes_on` (Review Focus 4: after a 401, the next poll 5 s later is made); `Nothing_is_polled_while_accept_is_off`.
- [ ] **Step 2: Run them.** Expected: FAIL to build.
- [ ] **Step 3: Implement `Connection`, then `RemoteAccess`, `RemotePanel`, `RemoteWindow` and the README.**
- [ ] **Step 4: Run the module tests, then the whole suite.** Expected: module tests PASS; whole suite as before (only `PillWindowTests.Grows_shrinks_tucks_and_leaves` failing, as on main).
- [ ] **Step 5: Check by hand on two test copies** (tell the user first: windows open on their screen): two `Deck.exe --data-folder` copies with different names, the same passphrase, a GitHub token and repository that the user enters, one accepting and sharing a temp folder; from the other, **Connect...**, browse, pull a file and compare its hash. Without the user's secrets, record that this check is still to do.
- [ ] **Step 6: Commit** "Connect to another PC and move files from the panel", push.

# App updates and meeting minutes: plan

**Spec:** docs/superpowers/specs/2026-12-26-app-updates-and-minutes-design.md. Inline execution, one fresh review at the end.

## Global constraints

- TreatWarningsAsErrors stays on. Tests are xUnit v3; WPF tests use `TestApplication.Run`.
- Plain, user-facing wording, like the rest of Deck. No company names in the repo.
- Never test against the real data folder; use `--data-folder` copies.

## Review focus

1. A list that cannot be read (offline, bad JSON, missing file) must not stop the other lists or Deck.
2. A download whose sha256 does not match is refused and deleted.
3. A module build made for another Deck is never offered.
4. Two `--add` requests close together both reach the running Deck.
5. A minutes file round-trips: what Deck wrote reads back to the same text, styles, bullets and images.

## Tasks

1. **Builds list** — `Deck.Core/Apps/AppBuilds.cs`: `record AppBuild(Id, Name, Version, File?, Sha256?, Deck?)`;
   `AppBuilds.Parse(string json, string listLocation, out problems)` resolves a relative `file` against the list;
   `AppBuilds.IsNewer(string candidate, string installed)`; `AppBuilds.Offer(IEnumerable<AppBuild>, string id, string installed, AppKind, string runningDeck)`.
   `build/record-build.ps1`, and `modules/builds.json` with Viewer and the bundled modules. Tests: `AppBuildsTests`.
2. **Finding updates** — `Deck.App/Apps/AppUpdates.cs`: `AppUpdates(AppManager, Func<IReadOnlyList<string>> lists, Func<string, Task<byte[]>> read, string downloads, Log)`;
   `CheckAsync()`, `Available` (id to build), `event Changed`, `FindAsync(id)`, `DownloadAsync(AppBuild) -> (string? Path, string? Problem)`. Tests: `AppUpdatesTests`.
3. **Update button and daily check** — `AppRow.Update` text and command; `MachineSettings.AppLists`; check a minute after start,
   then daily, from the one-second timer.
4. **Add command** — `AddRequests` (write, take) in the data folder; `SingleInstance` unchanged; `App` handles `--add`. Tests: `AddRequestsTests`.
5. **Extra lists in Settings** — a text box in Settings, Apps: one list per line, into `MachineSettings.AppLists`.
6. **Meeting minutes** — `modules/meeting-minutes`: `MinutesMarkdown` (lines to and from markdown, pure), `MinutesDocument`
   (FlowDocument to and from lines, with images), `MeetingMinutes : IDeckApp`, panel, window. Tests in `Deck.Modules.Tests`.
7. **Docs, review, fixes, install.**

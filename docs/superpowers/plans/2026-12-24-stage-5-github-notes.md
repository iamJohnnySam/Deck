# GitHub Notes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task.

**Goal:** A sticky note tied to one repository that lists its open issues and can add new ones.

**Architecture:** `Deck.Core/GitHub` talks to the GitHub API and turns every failure into a sentence, with no windows. `Deck.App/Notes` holds one feed per repository, shared by its notes, and the note's view. The repository name and the unsent draft are part of the note, so they follow the user; the issues themselves are cached on this PC only.

**Tech Stack:** C# / .NET 10, `HttpClient`, GitHub REST API version 2022-11-28.

**Spec:** `docs/superpowers/specs/2026-12-23-deck-design.md`, "Sticky notes"

## Global Constraints

- The token is kept in Windows Credential Manager or read from the GitHub CLI when needed. It is never in a file, a log, an error message or the save folder, and is sent only to `https://api.github.com`.
- Deck uses a GitHub CLI login only after the user chooses it.
- Issues cannot be closed, edited or commented on. Clicking one opens the browser.
- An unsent draft is never lost.
- The refresh time is a setting, 5 minutes by default.
- No third-party logos or artwork.

## Review Focus

1. A send that times out may still have worked: do not invite a duplicate.
2. Rate limits, including 60 requests an hour when not signed in.
3. A renamed or private repository; a redirect must never carry the token to another host.
4. Changing the repository or signing in again while a request is on its way.
5. Offline at start, with old issues shown and marked with their age.

### Task 1: Core

- `RepositoryName.TryParse(string?, out RepositoryName?)`: `owner/name` or any github.com address of it.
- `GitHubClient(HttpClient, Func<CancellationToken, Task<string?>> token, TimeProvider)`: `GetIssuesAsync`, `GetLabelsAsync`, `CreateIssueAsync`. Failures are a `GitHubException(GitHubProblem, message, RetryAt)`.
- `Note.Repository`, `Note.Draft`, `NoteKind.GitHub`.

### Task 2: Feeds, sign-in, the note's view and settings. ### Task 3: Check on screen, docs, independent review, one fix pass, merge.

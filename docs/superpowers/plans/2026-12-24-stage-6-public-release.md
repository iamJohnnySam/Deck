# Public Release Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Anyone can install Deck from GitHub, keep it up to date, and sign in to GitHub with their browser.

**Architecture:** Velopack makes the installer and the update files. `UpdateService` decides when to check and when to apply, over a small `IUpdateFeed`, so its rules are tested without an installation. `Deck.Core/GitHub/DeviceFlow` does the browser sign-in; `GitHubSignIn` keeps and renews the result. The repository address and GitHub app are build properties, so a fork can set its own.

**Tech Stack:** C# / .NET 10, WPF, Velopack 1.2.161, GitHub Actions, GitHub device flow.

**Spec:** `docs/superpowers/specs/2026-12-23-deck-design.md`, stage 6

## Global Constraints

- Installing, updating and running need no administrator rights.
- Installing, updating and uninstalling never touch the user's data in `%LOCALAPPDATA%\Deck` or the save folder. The program lives in `%LOCALAPPDATA%\DeckToolbar`.
- An update is never applied while Deck is in use, unless the user presses the button.
- Everything configurable is in settings.
- Tokens are kept in Windows Credential Manager only, never in a file, log or error message.
- No third-party logos or artwork.

## Review Focus

1. An update that fails to apply must not leave Deck restarting for ever.
2. `Deck.exe --get-secret` and a second launch while an update waits: neither may start the update.
3. A note with unsaved text when "Restart to update" is pressed.
4. No network, GitHub's request limit, and a copy that was not installed.
5. "Start with Windows" after installing over a built copy, after an update, and after uninstalling.
6. GitHub refresh tokens work once: two renewals at the same moment, or a renewal whose answer is lost.

### Task 1: Installer

- `Main` in `App.xaml.cs` runs `VelopackApp` before WPF, with automatic applying off.
- `StartupService.CommandFor(processPath)`: the launcher above `current`, when installed. `RemoveFor(root)` on uninstall, only if the entry is this installation's.
- `BuildInfo`: version, repository address, GitHub app id and name, from assembly metadata.
- `dotnet-tools.json` with `vpk`, a test workflow and a release workflow, `THIRD-PARTY-NOTICES.md`.

### Task 2: Updates

- `IUpdateFeed { IsInstalled, Pending, CheckAsync, DownloadAsync, ApplyAfterExit(restart) }`.
- `UpdateService`: `ApplyAtStart()`, `Tick()`, `CheckAsync()`, `ApplyAtExit()`, `Restart()`; states NotInstalled, UpToDate, Checking, Downloading, Ready, Failed.
- `MachineSettings.CheckForUpdates`, on by default. A page "About and updates" in the settings.

### Task 3: Browser sign-in

- `DeviceFlow(http, clientId, clock)`: `StartAsync`, `WaitAsync`, `RenewAsync`.
- `GitHubSignIn` gets the choice "Browser", shown only when the build has a GitHub app id. Leaving it deletes the token.
- `GitHubSignInWindow`: the code, a button that copies it and opens GitHub, and what to do for private repositories.

### Task 4: First start and README. ### Task 5: Install, update and uninstall for real, independent review, one fix pass, merge, release 0.9.0.

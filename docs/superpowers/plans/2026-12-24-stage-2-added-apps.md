# Stage 2: Added Apps Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Anyone can add an app to Deck from a folder or zip, and any AI can write one from a single guide.

**Architecture:** `Deck.Core` reads, checks, installs and removes apps without any Windows code. `Deck.App` turns each installed app into an `IDeckApp`: a web page in the panel, or a program with its own window. `AppCatalog` becomes changeable while Deck runs.

**Tech Stack:** as stage 1, plus Microsoft.Web.WebView2 1.0.4402.50 (`WebView2CompositionControl`).

**Spec:** docs/superpowers/specs/2026-12-23-deck-design.md, sections "Added apps" and "Right-click menu and app settings"

## Global Constraints

- Everything in stage 1's Global Constraints still applies.
- Installed apps live in `%LOCALAPPDATA%\Deck\apps\<id>`, on this PC only. Their settings and data are synced as `apps/<id>/settings.json` and `apps/<id>/data.json`.
- A newly added app is off until the user turns it on. An update that asks for more permissions or hosts is off until approved again.
- Permissions: `storage`, `notifications`, `links`. `network` lists host names only, reached over https.
- Limits: 2,000 files, 200 MB unpacked, 64 KB manifest, 1 MB of saved data per panel app.
- Secrets go in Windows Credential Manager only: never in files, logs, the page's settings or environment variables.
- Users are told plainly that a `window` app can do anything their account can.
- No sample or guide uses anyone else's name, logo or artwork.

## Findings from a trial

- `WebView2CompositionControl` draws inside the toolbar's transparent window. The ordinary `WebView2` control cannot.
- Serving pages through `WebResourceRequested` on `https://<id>.deck-app.invalid/` gives each app its own origin.
- That event does not see web sockets or WebRTC. A Content-Security-Policy header blocked web sockets, and removing `RTCPeerConnection` before page scripts run blocked WebRTC. All three layers are needed.

## Review Focus

1. **Zip holding `..\` paths, absolute paths or links:** refused, with nothing written outside the app's folder (Task 1).
2. **Install or update interrupted, or the app in use:** the previous version still works (Task 1).
3. **Update that quietly adds a permission or host:** it stays off until approved (Task 2).
4. **Page tries to reach an unlisted host, by any route, or to navigate away:** blocked (Task 3).
5. **App crashes, hangs or lacks WebView2:** a message shows in its panel and Deck keeps running (Task 3).

---

### Task 1: Read, check, install and remove

**Files:** `src/Deck.Core/Apps/AppManifest.cs`, `AppPackage.cs`, `AppLibrary.cs`; tests in `tests/Deck.Core.Tests/Apps/`

**Produces:**
```csharp
sealed record AppManifest(string Id, string Name, string Version, string Author, AppKind Kind, string Entry, string? Icon,
    IReadOnlyList<string> Permissions, IReadOnlyList<string> Network, IReadOnlyList<AppAction> Actions, IReadOnlyList<SettingDefinition> Settings)
{ static AppManifest? Parse(string json, out IReadOnlyList<string> problems); }
sealed class AppPackage : IDisposable { static AppPackage? Open(string folderOrZip, string workFolder, out IReadOnlyList<string> problems); AppManifest Manifest { get; } string Folder { get; } }
sealed class AppLibrary(string root) { IReadOnlyList<InstalledApp> All { get; } InstalledApp Install(AppPackage package); void Remove(string id); }
sealed record InstalledApp(AppManifest Manifest, string Folder);
```

- [ ] **Step 1:** Write failing tests: the spec's example parses to its exact values; each bad field gives a message naming the field; every problem is reported at once; unknown type, permission, setting type, wildcard host, duplicate key and out-of-range default are refused; `entry` and `icon` cannot leave the folder.
- [ ] **Step 2:** Write failing tests: a zip with one top folder opens; `..\`, absolute, drive and link entries are refused; the file and size limits hold even when the zip lies about sizes; a failed install keeps the old version; one broken installed app does not hide the others.
- [ ] **Step 3:** Implement, run all tests, commit `feat: read, check and install added apps`.

### Task 2: Catalogue, approval and secrets

**Files:** `AppCatalog.cs`, `AppDescriptor.cs`, `MachineSettings.cs`, `src/Deck.Core/Apps/AppApproval.cs`, `ISecretStore.cs`, `src/Deck.App/Platform/CredentialStore.cs`

- [ ] `AppCatalog.Add/Replace/Remove` raise `Changed`; the toolbar, shortcuts and Settings follow while open.
- [ ] `AppState.Approved` holds the permissions and hosts agreed to. `AppApproval.IsNeeded(manifest, state)` is true for anything new and false when an update asks for less.
- [ ] `SettingType.Secret` with a masked editor that never shows a saved value. Reset and removal delete it.
- [ ] Commit `feat: manage added apps while Deck runs`.

### Task 3: Panel apps

**Files:** `src/Deck.App/Apps/PanelApp.cs`, `PanelBridge.cs`, `deck-bridge.js`, `ContentPolicy.cs`

- [ ] `ContentPolicy.For(manifest)` builds the header; `IsAllowed(uri, manifest)` decides each request. Both are pure and tested.
- [ ] The page gets `window.deck`: `theme`, `settings.get/onChange`, `storage.get/set/remove`, `notify`, `openLink`, `onAction`. A call without its permission is rejected with a message naming the permission.
- [ ] No navigation away, new windows, downloads, dev tools or browser prompts for camera, location and similar.
- [ ] A crashed or missing WebView2 shows a message with Try again.
- [ ] Commit `feat: run panel apps`.

### Task 4: Window apps

**Files:** `src/Deck.App/Apps/WindowApp.cs`, `src/Deck.Cli/`

- [ ] Start with `DECK_APP_ID`, `DECK_DATA_FOLDER`, `DECK_SETTINGS_FILE`, `DECK_THEME` and `DECK_ACCENT`; a second click brings the window forward; actions start it with `--deck-action <id>`.
- [ ] `deck-secret get <key>` returns a secret only to a process Deck started for that app.
- [ ] Commit `feat: run window apps`.

### Task 5: Adding and removing in Settings

- [ ] "Add an app..." takes a folder or zip and shows name, author, version, type, permissions, hosts and the window-app warning before anything is installed.
- [ ] Remove asks separately about deleting saved data. An app's own window shows its version, author and permissions.
- [ ] Commit `feat: add and remove apps in Settings`.

### Task 6: Samples and the guide

- [ ] `samples/timer` (panel) and `samples/hello-window` (window), both installed and run on screen.
- [ ] `docs/BUILD_AN_APP.md`: complete on its own, to paste into any AI. Test it by giving it to a fresh agent with no other context and installing what it makes.
- [ ] Update the README. Run Release build and tests. One independent review of the branch, then merge.
- [ ] Commit `docs: explain how to build an app`.

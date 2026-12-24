# Deck Stage 1: Toolbar Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A working edge toolbar with tray icon, startup, main settings, right-click menus, per-app settings windows, safe saving and pinned items.

**Architecture:** `Deck.Core` holds every rule as plain, testable C# with no Windows calls. `Deck.App` is the WPF program: thin Windows services, view models and views. One toolbar window moves to whichever monitor called it.

**Tech Stack:** C# / .NET 10, WPF, CommunityToolkit.Mvvm 8.4.2, Microsoft.Extensions.DependencyInjection, System.Text.Json, xunit.v3 4.0.4.

**Spec:** `docs/superpowers/specs/2026-12-23-deck-design.md`

## Global Constraints

- Default side right; edge band 2 pixels; rest time 400 ms; a button press at the edge blocks opening until the pointer leaves it; close delay 400 ms.
- Default shortcut Ctrl+Alt+D. Escape closes. Opening by mouse never takes keyboard focus.
- Mouse trigger is off on a monitor showing a full-screen app; the shortcut still works.
- No administrator rights. Manifest: `asInvoker`, `PerMonitorV2`.
- No personal path, name or account anywhere in the code. Default save folder: `Documents\Deck`.
- Local files live in `%LOCALAPPDATA%\Deck`: `machine.json`, `data\` (working copy), `logs\`.
- View models contain no WPF types. All times come from `TimeProvider` or an argument.
- Every control is keyboard reachable and has an accessible name.

## Review Focus

1. **New PC joined to an existing save folder:** saved settings win over fresh defaults (Task 3).
2. **Save folder reachable but empty or half-loaded:** nothing local is deleted (Task 3).
3. **Opened by shortcut with the pointer elsewhere:** it stays open instead of closing after 400 ms (Task 1).
4. **Damaged settings file:** Deck starts with defaults, keeps the damaged file and says so (Task 2).
5. **Monitor unplugged while the toolbar is on it:** the toolbar closes and reopens correctly elsewhere (Task 5).

## Files

```
Deck.slnx  Directory.Build.props  .gitignore  .gitattributes  README.md
src/Deck.Core/
  Edge/       Geometry.cs EdgeTrigger.cs AutoClose.cs
  Storage/    JsonFileStore.cs SaveFolderSync.cs
  Settings/   MachineSettings.cs AppearanceSettings.cs Shortcut.cs
  Apps/       AppDescriptor.cs SettingDefinition.cs AppSettings.cs AppCatalog.cs AppMenu.cs
  Pins/       PinnedItem.cs PinList.cs
src/Deck.App/
  App.xaml(.cs) app.manifest DeckPaths.cs
  Platform/   MonitorService PointerService FullScreenDetector HotkeyService StartupService TrayIcon SingleInstance ItemLauncher
  Toolbar/    ToolbarWindow ToolbarViewModel ToolbarController
  Settings/   SettingsWindow SettingsViewModel AppSettingsWindow AppSettingsViewModel
  Themes/     ThemeService Light.xaml Dark.xaml Controls.xaml
  Apps/       SampleApp (loaded only with --sample-app)
tests/Deck.Core.Tests/   tests/Deck.App.Tests/
```

---

### Task 1: Solution and opening rules

**Files:** solution files, `src/Deck.Core/Edge/*`, `tests/Deck.Core.Tests/Edge/*`

**Produces:**
```csharp
enum Side { Left, Right }
readonly record struct PixelPoint(int X, int Y);
readonly record struct PixelRect(int X, int Y, int Width, int Height);   // Right and Bottom are exclusive
sealed record MonitorInfo(string Id, PixelRect Bounds, PixelRect WorkArea, double Scale, bool IsPrimary);
sealed record EdgeOptions(Side Side, TimeSpan Dwell, double ZoneStart = 0, double ZoneEnd = 1);
sealed class EdgeTrigger { string? Update(PixelPoint p, bool buttonDown, TimeSpan now, IReadOnlyList<MonitorInfo> monitors, EdgeOptions o); }
sealed class AutoClose { void Opened(bool byKeyboard, TimeSpan now); bool Update(bool pointerInside, bool hold, TimeSpan now); }
```
`EdgeTrigger.Update` returns a monitor id once, then not again until the pointer leaves the band. Vertical movement over 8 pixels, a held button or a change of monitor restarts the rest time. The caller passes only monitors where the trigger is allowed.

- [ ] **Step 1:** Create the projects (`net10.0`, nullable, warnings as errors), `.gitignore`, and `.gitattributes` with `* text=auto`.
- [ ] **Step 2:** Write failing tests, using monitors at (-1920,0) and (0,0), each 1920x1080:
  - `Rest_250ms_at_left_edge_opens_once`: x=0 at 0 ms gives null, 249 gives null, 250 gives the right monitor's id, 600 gives null
  - `Shared_edge_belongs_to_the_monitor_under_the_pointer`: Side.Right, x=-1 for 250 ms gives the left monitor's id
  - `Crossing_the_shared_edge_does_not_open`: x=0 at 0 ms, x=-40 at 30 ms, x=-200 at 300 ms are all null
  - `Third_pixel_is_outside_the_band`: x=2 for 1 s is null
  - `Held_button_blocks_and_release_restarts_the_wait`
  - `Sliding_along_the_edge_does_not_open`: 9 pixels down every 100 ms for 1 s is null
  - `Outside_the_zone_does_not_open`: zone 0.25 to 0.75, y=100 is null, y=540 opens
  - `Closes_400ms_after_leaving`, `Hold_prevents_closing`, `Returning_restarts_the_delay`
  - `Keyboard_open_waits_until_pointer_has_entered`: opened by keyboard, pointer outside for 5 s stays open; after entering and leaving it closes in 400 ms
- [ ] **Step 3:** Run `dotnet test`. Expected: FAIL.
- [ ] **Step 4:** Implement both classes.
- [ ] **Step 5:** Run `dotnet test`. Expected: PASS. Commit `feat: add edge trigger and auto-close rules`.

### Task 2: Settings and safe files

**Files:** `src/Deck.Core/Storage/JsonFileStore.cs`, `src/Deck.Core/Settings/*`, matching tests

**Produces:**
```csharp
sealed record LoadResult<T>(T Value, string? DamagedCopyPath);
sealed class JsonFileStore(string root, TimeProvider clock) {
  LoadResult<T> Load<T>(string relativePath) where T : new();
  void Save<T>(string relativePath, T value);
  event Action<string>? Saved; }                       // relative path
readonly record struct Shortcut(ShortcutModifiers Modifiers, string Key) { static bool TryParse(string text, out Shortcut s); }
sealed record MachineSettings { string SaveFolder; Side Side = Right; int DwellMs = 400; int CloseDelayMs = 400;
  double ZoneStart = 0; double ZoneEnd = 1; List<string> DisabledMonitors; string ToggleShortcut = "Ctrl+Alt+D";
  bool StartWithWindows = true; List<PinnedItem> Pins; Dictionary<string, AppState> Apps; }
sealed record AppState { bool Enabled = true; bool Hidden; int Order; string? Shortcut; }
enum ThemeChoice { System, Light, Dark }
sealed record AppearanceSettings { ThemeChoice Theme = System; string Accent = "#4F7CAC"; double Opacity = 1; int IconSize = 24; }
```

- [ ] **Step 1:** Write failing tests:
  - `Missing_file_gives_defaults_and_writes_nothing`
  - `Save_then_load_round_trips`
  - `Damaged_file_gives_defaults_and_is_kept`: content `{ not json` is preserved at `DamagedCopyPath`
  - `Interrupted_save_leaves_the_old_file`: a leftover `.tmp` is ignored
  - `Unknown_fields_survive_load_and_save` (a newer version's settings are not erased)
  - `Out_of_range_values_are_clamped`: dwell 50 to 2000, close delay 100 to 5000, opacity 0.5 to 1, icon size 16 to 48
  - `Shortcut_parses`: `ctrl+alt+d` becomes `Ctrl+Alt+D`; `D` alone and `Ctrl+` are rejected
- [ ] **Step 2:** Run `dotnet test`. Expected: FAIL.
- [ ] **Step 3:** Implement. Write to a temporary file in the same folder, flush, then replace. Keep unknown fields with `JsonExtensionData`.
- [ ] **Step 4:** Run `dotnet test`. Expected: PASS. Commit `feat: add settings and safe file saving`.

### Task 3: Save folder sync

**Files:** `src/Deck.Core/Storage/SaveFolderSync.cs`, `tests/Deck.Core.Tests/Storage/SaveFolderSyncTests.cs`

**Consumes:** files under `data\` written by `JsonFileStore`.

**Produces:**
```csharp
enum SyncState { UpToDate, FolderUnavailable, Failed }
sealed record SyncReport(SyncState State, IReadOnlyList<string> UpdatedLocally, IReadOnlyList<string> ConflictCopies, string? Error);
sealed class SaveFolderSync(string localRoot, string baselineFile, TimeProvider clock) {
  Task<SyncReport> SyncAsync(string saveFolder, CancellationToken ct);
  void Delete(string relativePath); }
```
The baseline stores the hash of each file at its last sync. Rules per file:

| Local vs baseline | Save folder vs baseline | Result |
|---|---|---|
| changed | same or missing | copy to save folder |
| same | changed | copy to local |
| changed | changed, different content | newer stays, other becomes `<name>.conflict-<yyyyMMdd-HHmmss>.json` |
| no baseline | both exist, different content | save folder wins, local becomes a conflict copy |
| same | missing | copy to save folder again, never delete locally |

Only an explicit `Delete` removes a file. It writes `.deck/deleted/<path>.json` with the time; other PCs then remove their copy unless theirs changed later.

- [ ] **Step 1:** Write one failing test per table row, plus:
  - `New_pc_takes_existing_settings_over_defaults`
  - `Empty_save_folder_never_deletes_local_files`
  - `Unavailable_folder_reports_and_keeps_local_changes`, then a later sync sends them
  - `Deleted_file_does_not_return_from_another_pc`
  - `Edit_after_delete_is_kept`
  - `Locked_file_reports_Failed_and_other_files_still_sync`
  - `Conflict_copies_are_not_synced_as_settings`
- [ ] **Step 2:** Run `dotnet test`. Expected: FAIL.
- [ ] **Step 3:** Implement. Only one sync runs at a time. A missing drive root means `FolderUnavailable`; if the root exists, create the folder.
- [ ] **Step 4:** Run `dotnet test`. Expected: PASS. Commit `feat: sync local data with the save folder`.

### Task 4: App catalog, menus, per-app settings and pins

**Files:** `src/Deck.Core/Apps/*`, `src/Deck.Core/Pins/*`, matching tests

**Consumes:** `JsonFileStore`, `MachineSettings`, `AppState`.

**Produces:**
```csharp
enum AppKind { BuiltIn, Panel, Window }
enum SettingType { Text, Number, Toggle, Choice, Colour, File, Folder, Shortcut }   // Secret arrives in stage 2
sealed record SettingDefinition(string Key, string Label, SettingType Type, JsonElement Default, double? Min = null, double? Max = null, IReadOnlyList<string>? Choices = null, bool Local = false);
sealed record AppAction(string Id, string Label);
sealed record AppDescriptor(string Id, string Name, AppKind Kind, string Icon, IReadOnlyList<AppAction> Actions, IReadOnlyList<SettingDefinition> Settings);
interface IDeckApp { AppDescriptor Descriptor { get; } object CreatePanel(AppSettings settings); void Invoke(string actionId); }
sealed class AppSettings { T Get<T>(string key); bool TrySet(string key, JsonElement value, out string? error); void Reset(); event Action<string>? Changed; }
sealed class AppCatalog { IReadOnlyList<IDeckApp> Visible { get; } IReadOnlyList<IDeckApp> All { get; } void SetEnabled(string id, bool on); void SetHidden(string id, bool hidden); }
enum MenuCommand { Open, Action, Settings, Hide, TurnOff, Remove, OpenLocation, Unpin }
sealed record MenuEntry(MenuCommand Command, string Label, string? ActionId = null, bool SeparatorBefore = false);
static class AppMenu { IReadOnlyList<MenuEntry> For(AppDescriptor app); IReadOnlyList<MenuEntry> For(PinnedItem pin); }
enum PinKind { Program, File, Folder, Link }
sealed record PinnedItem(string Id, string Name, PinKind Kind, string Target, string? Arguments, string? Icon);
static class PinList { bool TryCreate(string input, out PinnedItem? pin, out string? error); List<PinnedItem> Move(IReadOnlyList<PinnedItem> pins, string id, int newIndex); }
```
Synced settings go to `data\apps\<id>\settings.json`; `Local` settings go to `apps-local\<id>.json`.

- [ ] **Step 1:** Write failing tests:
  - `App_menu_order`: Open, the app's actions, Settings..., Hide from toolbar, Turn off; Remove... only for Panel and Window
  - `Pin_menu_order`: Open, Open file location, Settings..., Unpin; links have no Open file location
  - `Changing_one_app_leaves_another_untouched`, `Damaged_settings_affect_only_that_app`
  - `Number_outside_limits_is_rejected_with_a_message`, `Choice_must_be_listed`, `Reset_restores_defaults`
  - `Local_settings_are_not_in_the_synced_file`
  - `Hidden_app_is_in_All_but_not_Visible`
  - `Pin_kind_is_detected`: exe, lnk, document, folder, https; `javascript:` and an empty string are rejected
  - `Pinning_the_same_target_twice_is_rejected`, `Missing_target_is_kept`, `Move_reorders`
- [ ] **Step 2:** Run `dotnet test`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `dotnet test`. Expected: PASS. Commit `feat: add app catalog, menus, per-app settings and pins`.

### Task 5: Working toolbar window

**Files:** `src/Deck.App/` project, `Platform/*`, `Toolbar/*`, `Themes/*`, `tests/Deck.App.Tests/ToolbarControllerTests.cs`

**Consumes:** everything above.

**Produces:**
```csharp
interface IMonitorService { IReadOnlyList<MonitorInfo> Current { get; } event Action? Changed; }
interface IPointerService { PixelPoint Position { get; } bool AnyButtonDown { get; } }
interface IFullScreenDetector { bool IsFullScreen(MonitorInfo monitor); }
interface IHotkeyService { bool TryRegister(string id, Shortcut shortcut, Action action); void Unregister(string id); }
interface IToolbarSurface { void Show(MonitorInfo monitor, Side side, bool takeFocus); void Hide(); PixelRect Bounds { get; } bool HasActiveInput { get; } }
sealed class ToolbarController { void Tick(TimeSpan now); void Toggle(TimeSpan now); bool KeepOpen { get; set; } bool MenuOpen { get; set; } bool TriggerPaused { get; set; } }
```

- [ ] **Step 1:** Write failing controller tests with hand-written fakes:
  - `Mouse_open_does_not_take_focus`, `Shortcut_open_takes_focus_on_the_pointer_monitor`
  - `Full_screen_monitor_ignores_mouse_but_not_shortcut`, `Disabled_monitor_ignores_mouse`
  - `Open_menu_keep_open_or_active_input_prevents_closing`
  - `Unplugged_monitor_closes_the_toolbar`, then the next trigger opens on a remaining monitor
- [ ] **Step 2:** Run `dotnet test`. Expected: FAIL.
- [ ] **Step 3:** Implement the controller and Windows services. Read the pointer with `GetCursorPos` on a 30 ms timer; install no global mouse hook. Full screen means the foreground window covers the monitor's full bounds and is not the desktop or shell.
- [ ] **Step 4:** Build `ToolbarWindow`: borderless, topmost, absent from Alt+Tab, `WS_EX_NOACTIVATE` until clicked or opened by shortcut, positioned in physical pixels in the work area. Strip order: Keep open, apps, pins, +, settings gear. Slide in over 150 ms, or instantly when Windows animations are off.
- [ ] **Step 5:** Add the tray menu (Open, Settings, Pause edge trigger, Exit), single instance (a second launch opens the running toolbar), startup through `HKCU\...\Run`, and error logging to `logs\`.
- [ ] **Step 6:** Run `dotnet test`. Expected: PASS. Run the app and capture the toolbar on both monitors. Commit `feat: add toolbar window, tray and startup`.

### Task 6: Settings windows, right-click menus and pins on screen

**Files:** `src/Deck.App/Settings/*`, `Toolbar/*`, `Apps/SampleApp.cs`, `tests/Deck.App.Tests/*ViewModelTests.cs`

**Consumes:** `AppMenu`, `AppSettings`, `AppCatalog`, `PinList`, `SaveFolderSync`, `ToolbarController.MenuOpen`.

**Produces:** `SettingsViewModel`, `AppSettingsViewModel(AppDescriptor, AppSettings, AppState)`, and `IWindowService { void OpenSettings(string? page = null); void OpenAppSettings(string appId); void OpenPinSettings(string pinId); }`

- [ ] **Step 1:** Write failing view model tests:
  - `Shortcut_in_use_shows_error_and_keeps_the_old_one`
  - `Changing_save_folder_offers_copy_and_never_deletes_the_old_folder`
  - `Each_setting_type_gets_its_editor`, `Invalid_value_shows_its_message_and_is_not_saved`
  - `Opening_settings_twice_for_one_app_reuses_the_window`
  - `Hidden_app_can_be_restored_from_the_Apps_page`
- [ ] **Step 2:** Run `dotnet test`. Expected: FAIL.
- [ ] **Step 3:** Build main Settings. Pages: Appearance, Toolbar (side, delay, zone, monitors), Shortcuts, Startup and files (startup, save folder, sync state), Apps, Pins. Changes apply immediately.
- [ ] **Step 4:** Build the per-app settings window: common section (icon, shortcut, reset), then generated editors. Pins use the same window with name, icon, target and arguments.
- [ ] **Step 5:** Connect right-click, Menu key and Shift+F10 to `AppMenu`. Add pins with +, by dropping items while Keep open is on, and reorder by dragging. A missing target is dimmed with "Not found".
- [ ] **Step 6:** Add `SampleApp`, with one action and one setting of each type, loaded only with `--sample-app`.
- [ ] **Step 7:** Run `dotnet test`. Expected: PASS. Commit `feat: add settings windows, menus and pins`.

### Task 7: Real-screen check and README

**Files:** `README.md`, `docs/manual-checks.md`

- [ ] **Step 1:** Write `docs/manual-checks.md` and record a result for each check:
  - opens on both outer edges and on the shared edge; does not open when crossing between monitors
  - a maximised browser's scrollbar drags normally with Side set to left and to right
  - typing in another program continues when the toolbar opens by mouse
  - full-screen video blocks the mouse trigger; Ctrl+Alt+D still works
  - 100% and 150% scaling on different monitors
  - save folder unavailable at start, then available
  - light, dark and system themes; keyboard-only use of the strip, menus and settings
  - starts after signing in to Windows
  - idle CPU stays under 1% and memory is recorded
- [ ] **Step 2:** Run each check against a Release build. Fix failures, adding a test first where the rule lives in `Deck.Core`. List any check that needs the user.
- [ ] **Step 3:** Write the README: what Deck does, how to build and run it, where files are kept.
- [ ] **Step 4:** Run `dotnet build -c Release` and `dotnet test -c Release`. Expected: no warnings, all pass. Commit `docs: add README and manual checks`.

## Left for later stages

The Secret setting type and Remove... for added apps (stage 2), the stop shortcut (stage 3), notes and their 30-day bin (stage 4), the installer (stage 6), the launch blog post (stage 7). Keep the screenshots from Tasks 5 and 7 that contain no personal content; the post can use them.

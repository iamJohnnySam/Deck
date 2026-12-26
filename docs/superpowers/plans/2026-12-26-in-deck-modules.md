# Modules that run inside Deck Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a `module` kind of app that Deck loads into itself and shows as a toolbar panel, move the Auto clicker and the Mouse mover into `modules/`, and have Deck add its own modules at start.

**Architecture:** A module is a .NET library built against `Deck.dll` and `Deck.Core.dll`, loaded into its own `AssemblyLoadContext` from memory, with Deck's assemblies shared. The safety parts of the tools (`Tool`, `StopSwitch`, ticker, mouse, mark, `RunningTools`) stay in Deck; only each tool's own logic moves. Deck's install folder carries `modules/<id>/`, which Deck installs, updates or leaves alone at every start.

**Tech Stack:** .NET 10, WPF, xUnit v3, `System.Reflection.Metadata`, `System.Runtime.Loader`.

**Spec:** `docs/superpowers/specs/2026-12-26-in-deck-modules-design.md`

## Global Constraints

- The app ids stay `auto-clicker` and `mouse-mover`, and every setting key, label, type, default, limit and `local` flag stays exactly as in today's `Describe()` methods.
- The tools' glyphs stay: `\uE962` for the Auto clicker, `\uE7C2` for the Mouse mover.
- The `module` ask reads "Run inside Deck, with no limits".
- A module built against another version of the `Deck` assembly is refused with: `{name} was made for Deck {built}, and this is Deck {running}. Add a version made for this one.`
- `Directory.Build.props` treats warnings as errors; every new project builds clean.
- Deck's repository is public: no company names in code, docs or commits.
- Baseline before the change: 726 tests pass. None may be lost: tool tests move, they are not deleted.

## Review Focus

- A tool the user had turned off, hidden or moved on the toolbar keeps that state after the update. Test in Task 5.
- A bundled module the user removed is not added back at the next start. Test in Task 5.
- A module built for another Deck version is left off with the message above, and the other apps still load. Test in Task 3.
- A loaded module's DLL is not locked, so it can be updated or removed while Deck runs. Test in Task 3.
- A running tool from a module still stops on the stop shortcut, on lock, and when the module is turned off or removed. Tests in Tasks 1 and 4.

---

### Task 1: Make the shared tool parts general

**Files:**
- Modify: `src/Deck.App/Tools/Tool.cs`, `ToolPanelViewModel.cs`, `ToolPanel.xaml`, `RunningTools.cs`, `AutoClicker.cs`, `MouseMover.cs`, `src/Deck.App/App.xaml.cs`
- Create: `src/Deck.Core/Tools/MouseButton.cs` (the `MouseButton` enum moves out of `ClickRun.cs`, because `IMouse` in Deck uses it)
- Test: `tests/Deck.App.Tests/ToolTests.cs`

**Interfaces:**
- Produces: `public record ToolAction(string Label, Action Run)`; `public virtual ToolAction? SecondAction => null` and `public virtual bool StartsWithDeck => false` on `Tool`; `RunningTools(AppCatalog catalog)`, which follows `catalog.All.OfType<Tool>()` and subscribes to tools as they appear.
- `AutoClicker` overrides `SecondAction` with `new("Choose the fixed point", PickPoint)`; `MouseMover` overrides `StartsWithDeck`. `ToolPanelViewModel` binds the button to `SecondAction` (shown when not null) instead of testing for `AutoClicker`.

- [ ] **Step 1:** Add tests `A_tool_put_in_the_catalog_later_is_followed` (Put a tool into an `AppCatalog` after `RunningTools` is made, start it, assert `Summary == "Auto clicker is running"` and that `Changed` fired) and `A_running_tool_stops_when_turned_off` (start, `catalog.SetEnabled(id, false)`, assert `IsRunning == false`).
- [ ] **Step 2:** Run `dotnet test --project tests/Deck.App.Tests -c Release`. Expected: the two new tests fail to build (no `RunningTools(AppCatalog)`).
- [ ] **Step 3:** Make the changes above; `App.xaml.cs` passes the catalog instead of the tools array.
- [ ] **Step 4:** Run the Deck.App tests. Expected: all pass, including every existing `ToolTests` test.
- [ ] **Step 5:** Commit: "Make the tool panel and running tools work for any tool".

### Task 2: The `module` kind in the manifest

**Files:**
- Modify: `src/Deck.Core/Apps/AppDescriptor.cs` (`AppKind.Module`), `AppManifest.cs`, `AppAsk.cs`
- Test: `tests/Deck.Core.Tests/Apps/` (the existing manifest tests file)

**Interfaces:**
- Produces: `"type": "module"` parses to `AppKind.Module`, with `entry` ending in `.dll`; `Describe` gives `Asks = ["module", ...permissions, ...hosts]`; `AppAsk` words `module` as in Global Constraints. The type problem message becomes "type must be panel, window or module."

- [ ] **Step 1:** Tests: `A_module_names_a_dll` (parses, `Kind == AppKind.Module`, `Describe(folder).Asks[0] == "module"`), `A_module_entry_must_be_a_dll` (entry `x.exe` gives the problem "entry must end in .dll."), and `AppAsk.Describe` of a module app contains "Run inside Deck, with no limits".
- [ ] **Step 2:** Run the Deck.Core tests. Expected: the new tests fail.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the Deck.Core tests. Expected: all pass.
- [ ] **Step 5:** Commit: "Let deck.json describe a module".

### Task 3: Load modules into Deck

**Files:**
- Create: `src/Deck.App/Apps/ModuleLoader.cs`
- Modify: `src/Deck.App/Apps/AppManager.cs`, `src/Deck.App/App.xaml.cs`
- Test: `tests/Deck.App.Tests/ModuleLoaderTests.cs`, `AppManagerTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class ModuleException(string message) : Exception(message)`.
  - `public static Version? ModuleLoader.BuiltFor(string dllPath)`: the version of the `Deck` assembly that the DLL references, read with `System.Reflection.Metadata` without loading it; null when it references none.
  - `public static IDeckApp ModuleLoader.Load(InstalledApp app, IReadOnlyList<object> offered, Version running)`: refuses with the Global Constraints message when `BuiltFor` differs from `running`. It loads the entry from a `MemoryStream` into a new `AssemblyLoadContext` named after the id, whose `Load` returns null for any assembly the default context already has. It finds the one public non-abstract `IDeckApp` type, and calls its public constructor, filling each parameter with the item of `offered` assignable to it; `app.Manifest.Describe(app.Folder)` is always offered. It throws `ModuleException` when there is no such type, more than one, or a parameter nobody offers ("{name} needs {type}, which Deck does not offer.").
- `AppManager`'s `create` may throw `ModuleException`. `LoadInstalled` skips that app and adds the message to `public IReadOnlyList<string> LoadProblems`; `Install` returns the message. `App.xaml.cs` creates modules with `offered = [toolServices]` and `running = typeof(App).Assembly.GetName().Version`, and notifies once if `LoadProblems` is not empty.

- [ ] **Step 1:** Tests. Each copies the test assembly into a temp app folder with a module `deck.json`. A test class `TestModule(AppDescriptor d) : IDeckApp` sits in the test assembly.
  - `A_module_is_made_with_its_descriptor`: `Descriptor.Id` matches deck.json.
  - `A_module_for_another_Deck_is_refused`: `running` = 9.9.9 gives a `ModuleException` whose message contains "made for Deck".
  - `The_dll_is_not_locked_after_loading`: `File.Delete(entry)` succeeds after `Load`.
  - `BuiltFor_reads_the_Deck_version` equals `typeof(App).Assembly.GetName().Version`.
  - In `AppManagerTests`: `A_module_that_cannot_load_leaves_the_others`.
- [ ] **Step 2:** Run the Deck.App tests. Expected: the new tests fail.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run all tests. Expected: all pass.
- [ ] **Step 5:** Commit: "Load modules into Deck".

### Task 4: Move both tools into modules

**Files:**
- Create: `modules/Directory.Build.props`, `modules/auto-clicker/{AutoClicker.csproj,deck.json,AutoClicker.cs,ClickRun.cs}`, `modules/mouse-mover/{MouseMover.csproj,deck.json,MouseMover.cs,MovePath.cs,ActiveHours.cs}`, `tests/Deck.Modules.Tests/{Deck.Modules.Tests.csproj,ModuleManifestTests.cs}`
- Move (with `git mv`): `tests/Deck.App.Tests/ToolTests.cs` and `tests/Deck.Core.Tests/Tools/ToolRulesTests.cs` into `tests/Deck.Modules.Tests/`
- Delete: `src/Deck.App/Tools/AutoClicker.cs`, `MouseMover.cs`, `src/Deck.Core/Tools/ClickRun.cs`, `MovePath.cs`, `ActiveHours.cs`
- Modify: `Deck.slnx` (the two modules and the test project), `src/Deck.App/App.xaml.cs`

**Interfaces:**
- Consumes: `Tool`, `ToolServices`, `ToolAction` (Task 1); `AppKind.Module` (Task 2).
- Produces:
  - Constructors `AutoClicker(AppDescriptor descriptor, ToolServices services) : Tool(descriptor with { Icon = "\uE962" }, services)`, and the same for `MouseMover` with `\uE7C2`. Namespaces `Deck.Modules.AutoClicker` and `Deck.Modules.MouseMover`.
  - `modules/Directory.Build.props` imports the root props and sets `net10.0-windows10.0.17763.0`, `UseWPF`, and `ProjectReference` to `src/Deck.App` with `Private="false"`. It copies `deck.json` to the output, and after build copies the module's DLL and `deck.json` into `src/Deck.App/bin/$(Configuration)/net10.0-windows10.0.17763.0/modules/<folder name>/`.
  - A test helper `ModuleDescriptor.Of(string id)` that parses `modules/<id>/deck.json`, copied to the test output.
- Each `deck.json`: `manifestVersion` 1, the id, name "Auto clicker" or "Mouse mover", `type` module, `entry` `AutoClicker.dll` or `MouseMover.dll`, actions `start`/`stop` with today's labels, and today's settings in today's order. The 48 times are written out; the days come Monday first with keys `monday`…`sunday` and labels "Run on Monday"….

- [ ] **Step 1:** `ModuleManifestTests`: for each module, the parsed settings' `(Key, Label, Type, Default, Min, Max, Choices, Local)` equal a table in the test, copied from today's `Describe()` before it is deleted. This pins that settings carry over.
- [ ] **Step 2:** Move the tool tests. Their setup builds the tools from `ModuleDescriptor.Of(...)`; the fakes they use from Deck.App.Tests are linked as files, as `TestSupport.cs` already is.
- [ ] **Step 3:** Run `dotnet test --solution Deck.slnx -c Release`. Expected: it fails to build until the modules exist.
- [ ] **Step 4:** Create the modules and delete the old files. `App.xaml.cs` no longer makes the tools.
- [ ] **Step 5:** Run all tests. Expected: all pass, 726 plus the new ones. `src/Deck.App/bin/Release/.../modules/` holds both modules.
- [ ] **Step 6:** Commit: "Move the auto clicker and the mouse mover into modules".

### Task 5: Deck adds its own modules

**Files:**
- Create: `src/Deck.App/Apps/BundledModules.cs`
- Modify: `src/Deck.Core/Settings/MachineSettings.cs` (`public List<string> ModulesAdded`), `src/Deck.App/Apps/AppManager.cs`, `src/Deck.App/App.xaml.cs`, `build/package.ps1`
- Test: `tests/Deck.App.Tests/BundledModulesTests.cs`

**Interfaces:**
- Consumes: `ModuleLoader.BuiltFor` (Task 3).
- Produces:
  - `public static IReadOnlyList<string> BundledModules.Add(string bundledRoot, AppManager manager, LiveSettings<MachineSettings> machine)`: returns problems. It runs before `LoadInstalled`, and for each `bundledRoot/<id>/deck.json`:
    - if it is not installed and its id is not in `ModulesAdded`: install it;
    - if it is installed and `BuiltFor` differs from the bundled one: update it;
    - if it is not installed but its id is in `ModulesAdded`: skip it.
  - Installing records the id in `ModulesAdded`.
  - `AppManager.InstallBundled(AppPackage package)` installs into the library and sets `Approved` to the package's asks, without putting it into the catalog or touching `Enabled`, `Hidden` or `Order`.
- `package.ps1` builds each `modules/*/` project that has a `deck.json` with `-p:Version=$Version` into `$publish/modules/<folder>`. `App.xaml.cs` passes `Path.Combine(AppContext.BaseDirectory, "modules")`.

- [ ] **Step 1:** Tests:
  - `A_new_module_is_added_and_approved`;
  - `Existing_toolbar_state_is_kept` (state `Enabled=false, Hidden=true, Order=3` for `auto-clicker` beforehand, the same afterwards, and `IsOn` false only because it is off);
  - `A_removed_module_stays_removed`;
  - `A_module_built_for_another_Deck_is_updated`.
- [ ] **Step 2:** Run the Deck.App tests. Expected: the new tests fail.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run all tests. Expected: all pass.
- [ ] **Step 5:** Run `./build/package.ps1 -Version 0.9.3 -Output artifacts/try`. Expected: `artifacts/publish/modules/auto-clicker/AutoClicker.dll` and `deck.json` exist, with no copies of `Deck.dll`.
- [ ] **Step 6:** Commit: "Add Deck's own modules at start".

### Task 6: Documents

**Files:**
- Modify: `docs/BUILD_AN_APP.md` (a "Modules" section: what one is, the `module` type, what the constructor can ask for, version lock, full trust), `modules/README.md` (rows for both tools), `README.md` (the two tool lines say they are modules that come with Deck), `docs/manual-checks.md` (add "Updating from 0.9.2 keeps the clicker and the mover, with their settings")

- [ ] **Step 1:** Write the changes.
- [ ] **Step 2:** Run all tests once more. Expected: all pass.
- [ ] **Step 3:** Commit: "Describe modules".

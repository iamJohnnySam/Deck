# Auto Clicker and Mouse Mover Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Two built-in tools: one clicks for the user, the other keeps the PC awake and active while the user is away.

**Architecture:** Timing, hours, paths and idle rules are plain classes in `Deck.Core/Tools`, driven by a clock value. `Deck.App/Tools` holds the real mouse behind `IMouse`, the two tools (`IDeckApp` + `ITool`), one `StopSwitch` they share, and one panel view for both.

**Tech Stack:** C# / .NET 10, WPF, CommunityToolkit.Mvvm, Win32 `SendInput`, `GetLastInputInfo`, high-resolution waitable timer.

**Spec:** `docs/superpowers/specs/2026-12-23-deck-design.md`, "Built-in tools"

> **As built:** both tools run on the UI thread with a precise timer, so `Beat`, `IsAlive` and `IdleWatch` below were not needed, and `ITool` became the `Tool` base class.

## Global Constraints

- Interval from 10 ms. Countdown 3 seconds by default.
- One stop shortcut, Ctrl+Alt+S by default. If it cannot be registered, neither tool starts.
- After a stop returns, not one more click is sent.
- Clicks never land on Deck itself, and never on a program running as administrator.
- Every choice is a setting. Screen positions and "start with Deck" stay on this PC.
- No logos, names or artwork of other products.

## Review Focus

1. Deck freezes while clicking: the stop shortcut cannot be heard, so clicking must end by itself.
2. The user moves the mouse during a mouse-mover path: the mover must let go at once and not pull the pointer back.
3. Deck's own input must not count as the user being active, and real input just after it must.
4. The PC sleeps, locks, or loses a monitor while a tool runs: no burst of late clicks, and no clicks at a point that is gone.
5. Active hours that pass midnight, and "all day".

### Task 1: Rules (`Deck.Core/Tools`)

- `ClickPlan(MouseButton Button, bool Twice, TimeSpan Every, int Count, PixelPoint? At)`; `ClickRun(ClickPlan, TimeSpan firstAt)` with `Plan`, `NextAt`, `Done`, `IsFinished`, `IsDue(now)`, `Took(now, clicked)`.
- `ActiveHours(IReadOnlySet<DayOfWeek> Days, TimeSpan From, TimeSpan Until)`, `Includes(DateTime local)`.
- `IdleWatch`: `Sent(now)`, `Observe(lastInput)`, `LastReal`.
- `MovePath.Points(MovePattern, distance, origin, screen, stepPixels, Random)`; always ends at the origin.
- `ScreenCoordinate.ToAbsolute(pixel, start, size)`: Windows must turn it back into exactly the same pixel.
- [ ] Failing tests, then code. Commit `feat: timing rules for the clicker and mover`.

### Task 2: Stop switch and tools (`Deck.App/Tools`)

- `ITool { string Id; bool IsRunning; event Action? RunningChanged; void Stop(); }`
- `StopSwitch(IHotkeyService, LiveSettings<MachineSettings>, TimeProvider)`: `Add(ITool)`, `string? Arm()`, `Release()`, `StopAll()`, `string? Change(string)`, `Beat()`, `IsAlive`.
- `IMouse` and `Mouse`; `AutoClicker`; `MouseMover`.
- [ ] Failing tests with a fake mouse, then code. Commit `feat: auto clicker and mouse mover`.

### Task 3: Panels, indicator, settings

- `ToolPanel` view, dot on the strip icon, dot and text on the tray icon, tray Stop, stop shortcut on the Shortcuts page, stop on lock, turn-off and exit.
- [ ] Commit `feat: panels and running indicator for the tools`.

### Task 4: Check on screen, README, independent review, one fix pass, merge.

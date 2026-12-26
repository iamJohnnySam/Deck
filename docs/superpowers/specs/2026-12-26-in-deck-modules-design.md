# Modules that run inside Deck: the mouse tools first

## Intent

Deck is a toolbar, and what it does comes from things added to it: a panel (a web page) or a module. All of them live in this repository, in `modules/`, and anyone can add or remove them. Deck's own code keeps only the toolbar and the services that add-ons share.

The first to move out are the Auto clicker and the Mouse mover. Sticky notes follows later, as its own piece of work, because notes are user data that syncs between PCs.

## Goals

- A third kind of added app, `module`: a .NET library that Deck loads into itself, whose panel shows in the toolbar exactly as the built-in tools' panels do now.
- The Auto clicker and the Mouse mover become two modules, `modules/auto-clicker` and `modules/mouse-mover`, with the same ids, settings, actions and behaviour as today.
- People who update Deck keep both tools without doing anything, with their settings and toolbar places.
- Others can write modules: [Build an app](../../BUILD_AN_APP.md) says how.

## Non-goals

- Moving Sticky notes. Later.
- Unloading a module without restarting Deck.
- A stable module interface across Deck versions.

## Anti-goals

- A mouse module that can skip Deck's safety: the stop shortcut, stopping when Windows locks, the mark on screen.
- Losing anyone's tool settings or their place on the toolbar in the update.
- Making Deck's download noticeably larger.

## Approaches

1. **Modules loaded into Deck (chosen).** A module is a library built against Deck. Deck loads it and shows its panel like a built-in one. It can use Deck's services directly, so the safety parts stay in Deck and every mouse module gets them. Cost: a broken module runs inside Deck and can harm it, and a module must be built for the Deck version it runs in.
2. **Separate programs (window apps).** Isolated and already supported, but they cannot show a panel in the toolbar, and each would carry its own .NET (about 30 MB each) and its own copy of the safety code. Rejected: Engineer wants panels.
3. **Web-page panels that are allowed to move the mouse.** Keeps the panel and the web page's limits, but timing from a web page is less exact, and the stop protections would have to be rebuilt as a page interface. Rejected.

## Design

### What a module is

`deck.json` with `"type": "module"` and an `entry` that is a `.dll` in the app's folder. Name, icon, actions and settings come from `deck.json`, as for every added app. Adding one asks the user to agree to "Run inside Deck, with no limits" (ask `module`), worded like the `program` ask of a window app.

The library has one public class that implements `IDeckApp`. Deck creates it with a public constructor whose parameters Deck fills by type, from what it offers modules: the app's `AppDescriptor` (from `deck.json`) and `ToolServices`. A constructor asking for anything else is refused with a message naming it. More services are offered when Notes moves.

A module is built against Deck's own assemblies (`Deck.dll`, `Deck.Core.dll`) and does not carry copies of them. Deck checks the version of `Deck` the module was built against and refuses one made for another version, saying which version it needs.

Deck loads each module into a load context of its own, read from memory, so its files are not locked: it can be updated or removed while Deck runs, and the new version takes effect when Deck next starts. Deck's own assemblies are shared with the module, so the module's types are Deck's types.

If a module cannot be loaded, it is left off the toolbar, the reason is logged, and Deck says so once in a notification. Deck carries on.

### What stays in Deck

`Tool` (the base of both tools), `ToolServices`, the tool panel, `StopSwitch`, `PrecisionTicker`, `Mouse`, the running mark and `RunningTools`. These are the shared safety services. Two things in them name a tool today and become general:

- The "Choose the fixed point" button is shown for any tool that offers a second action (`Tool.SecondAction`), not only for the Auto clicker.
- Starting with Deck is asked of any tool (`Tool.StartsWithDeck`), not only of the Mouse mover.

`RunningTools` follows whichever tools are in the catalog, as modules come and go, instead of a fixed list.

### What moves out

- `modules/auto-clicker`: `AutoClicker.cs`, `ClickRun.cs` and its `deck.json`.
- `modules/mouse-mover`: `MouseMover.cs`, `MovePath.cs`, `ActiveHours.cs` and its `deck.json`.
- Their tests move to `tests/Deck.Modules.Tests`, which is in `Deck.slnx`, so Deck's checks still run them.

Each tool takes its `AppDescriptor` in its constructor instead of building it; the settings list moves to `deck.json`. The panel glyphs stay, by keeping the descriptor's font icon when `deck.json` names no picture.

### Deck adds its own modules

Deck's install folder has `modules/<id>/` for each module of this repository, built with Deck. At every start, before the added apps are loaded, Deck compares them with what is installed:

- not installed, and never added before: install it, agree to its asks, and keep the toolbar state the user already had for that id;
- installed with another version: update it;
- not installed, but added before: the user removed it, so leave it out.

What has been added is kept in the machine settings (`ModulesAdded`). The user's settings carry over because the ids stay the same and settings are stored by id.

Built with the solution, each module also copies itself into Deck's build output, so `dotnet run` and the tests see it.

## Decided by Engineer

- Modules show as panels in the toolbar ("Modules, Panels, same thing").
- Deck adds its own modules for existing users.
- Mouse tools first, Notes later.
- The SharePoint app, once its own session has finished it, becomes a generic, configurable module here too.

## Left to the builder

Names of classes and settings, how the loader reports problems, and the exact tests.

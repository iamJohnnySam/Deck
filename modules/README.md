# Modules

Apps for Deck that are not built into it. Each folder here is one app.

- A **module** runs inside Deck and comes with it: Deck adds it at start. Anyone who removes one can add it again from Deck's install folder, `modules`.
- Any **other** app is added by hand: open Settings, Apps, and add its folder or zip. Each release of Deck has the zips under its assets, so they need no building.

| Folder | Type | What it does |
|--------|------|--------------|
| [auto-clicker](auto-clicker) | module | Clicks any mouse button, once or twice, from every 10 ms, at the pointer or a fixed point, until you stop it or after a set number. |
| [mouse-mover](mouse-mover) | module | Moves the pointer a little and back when the PC has not been used for a while, on the days and hours you choose. |
| [viewer](viewer) | window | Opens 3D CAD files (STEP, IGES, STL and more), DXF drawings and PDFs, with measuring, section and markup. Runs on modest PCs. |

The modules are built with Deck (`dotnet build Deck.slnx`) and their tests are in `tests/Deck.Modules.Tests`. The other apps have a `README.md` saying how to build them. [Build an app](../docs/BUILD_AN_APP.md) covers how each type talks to Deck.

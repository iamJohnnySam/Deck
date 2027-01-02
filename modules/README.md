# Modules

Apps for Deck that are not built into it. Each folder here is one app.

- A **module** runs inside Deck and comes with it: Deck adds it at start. Anyone who removes one can add it again from Deck's install folder, `modules`.
- Any **other** app is added by hand: open Settings, Apps, and add its folder or zip. Each release of Deck has the zips under its assets, so they need no building.

| Folder | Type | What it does |
|--------|------|--------------|
| [auto-clicker](auto-clicker) | module | Clicks any mouse button, once or twice, from every 10 ms, at the pointer or a fixed point, until you stop it or after a set number. Can pause while you move the mouse. |
| [meeting-minutes](meeting-minutes) | module | Minutes of a named meeting, with its date and times or the full day: bold, italic, underline, strikethrough, bullets, headings and pictures, saved as a markdown file per meeting. |
| [mouse-mover](mouse-mover) | module | Moves the pointer a little and back when the PC has not been used for a while, on the days and hours you choose. |
| [remote-access](remote-access) | module | Browse the folders another PC with Deck shares, and move files between them over an encrypted link. Needs a private GitHub repository for the PCs to find each other. |
| [ssh](ssh) | module | Saved SSH sessions. Click one and it opens in a window of its own, signed in with its saved password (kept in Windows Credential Manager) or key. Uses Windows' own OpenSSH Client. |
| [video-downloader](video-downloader) | module | Downloads videos, playlists or only their sound with yt-dlp, from a link or from a button in Edge that finds the videos on a page. |
| [viewer](viewer) | window | Opens 3D CAD files (STEP, IGES, STL and more), DXF drawings and PDFs, with measuring, section and markup. Runs on modest PCs. |

## Versions and updates

[builds.json](builds.json) lists every app's latest build: its version, where its zip is and its checksum, and for a module the Deck version it was made for. Deck reads it a minute after it starts and then once a day, and Settings, Apps shows **Update to x.y.z** beside an app that has a newer build. The update opens the same review as adding, so nothing changes without you.

Nobody edits the list by hand. After building an app's zip and putting it where it will be downloaded from:

```powershell
./build/record-build.ps1 -Zip modules/viewer/out/Viewer.zip -Url https://github.com/iamJohnnySam/Deck/releases/download/viewer-1.0.1/Viewer.zip
```

With no arguments it records the modules that come with Deck. An app that is not public can have a list of its own, such as a builds.json on OneDrive (`-List`), added under Settings, Apps, More builds lists.

`Deck.exe --add <zip, folder or app id>` opens the add review in the running Deck, which is how someone else, or an AI, can add an app for you. An id is looked up in the builds lists.

The modules are built with Deck (`dotnet build Deck.slnx`) and their tests are in `tests/Deck.Modules.Tests`. The Edge add-on's are run with `node --test "modules/video-downloader/test/*.test.mjs"`. The other apps have a `README.md` saying how to build them. [Build an app](../docs/BUILD_AN_APP.md) covers how each type talks to Deck.

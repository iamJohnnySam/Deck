<img src="docs/images/logo.svg" width="96" alt="Deck logo">

# Deck

A free toolbar for Windows that waits at the edge of every monitor and slides out when you want it. It holds your sticky notes, GitHub issues, pinned programs, an auto clicker, a mouse mover, and any app that you or an AI make for it.

![Deck open at the right of the screen, with a checklist, a note and a reminder on the desktop](docs/images/deck.png)

## Install

1. Download **[the setup program](https://github.com/iamJohnnySam/Deck/releases/latest/download/DeckToolbar-win-Setup.exe)** (about 85 MB) and run it. It needs no administrator rights.
2. Windows will probably say **"Windows protected your PC"**, because the program is not signed: a certificate costs money every year, and this is a free project. If you are happy to go on, choose **More info**, then **Run anyway**. Everything Deck does is in this repository, and every release is [built from it by GitHub](.github/workflows/release.yml).
3. Rest the mouse on the right edge of the screen for a moment, or press **Ctrl+Alt+D**.

Deck works on 64-bit Windows 11, and Windows 10 from version 1809. It starts with Windows and looks for a new version once a day. Both can be turned off in its settings.

**To remove it,** use Windows' own list of installed apps. Your notes and settings are kept. To remove those too, delete `%LOCALAPPDATA%\Deck` and your save folder, and the entries that start with `Deck:` in Windows Credential Manager.

> Deck is new. It is well tested by its own tests, but it has not been on many different PCs yet. If something is wrong, please [say so](https://github.com/iamJohnnySam/Deck/issues).

## What it does

- **Opens from any monitor.** Rest the pointer on the screen edge, or press Ctrl+Alt+D. It is the same toolbar everywhere.
- **Stays out of the way.** Opening by mouse never takes keyboard focus. Pressing or dragging at the edge, such as on a scrollbar, does not open it, and neither does the mouse over a full-screen app.
- **Pins** programs, files, folders and links. Right-click an empty part of the bar to add one, or turn on **Keep open** and drag them in.
- **Sticky notes.** Plain notes, checklists and reminders that float on the desktop in seven colours. Search them in the panel, hide the ones you don't need, and get deleted ones back from the bin for 30 days.
- **GitHub issues on your desktop.** Tie a note to a repository to see its open issues with their labels, and add a new one without leaving what you are doing. Click an issue to open it in your browser.
- **Reminders** once or repeating, with snooze. Any you missed while the PC was off are waiting when Deck next starts.
- **Auto clicker.** A module that comes with Deck. Any mouse button, once or twice, from every 10 ms, at the pointer or a fixed point, until you stop it or after a set number. It can pause while you move the mouse.
- **Meeting minutes.** A module that comes with Deck. Name a meeting, give its date and times or the full day, and take minutes with styles, bullets, headings and pictures. Each meeting is a markdown file.
- **Video downloader.** A module that comes with Deck. Paste a link, or press its button in Edge, which finds the videos on a page. Choose the quality and where to save, take a whole playlist or only its sound, or download incognito so that Deck keeps no record. It uses [yt-dlp](https://github.com/yt-dlp/yt-dlp), which Deck gets when you ask, and [FFmpeg](https://ffmpeg.org).
- **SSH.** A module that comes with Deck. Save your sessions and open one with a click, in a window of its own, signed in with its password or key. Passwords stay in Windows Credential Manager.
- **Remote access.** A module that comes with Deck. Browse the folders another of your PCs shares and move files between them, encrypted with your own passphrase. Off until you [set it up](modules/remote-access/README.md).
- **Mouse mover.** A module that comes with Deck. Moves the pointer a little and back when the PC has not been used for a while. Choose the wait, movement, days and hours. It lets go as soon as you take the mouse.
- **One shortcut stops both:** Ctrl+Alt+S, which you can change. Neither starts without it, and both stop when Windows locks.
- **Apps you can add.** Make one yourself, or ask any AI to make one with [this guide](docs/BUILD_AN_APP.md). You see what an app asks for before it is added.
- **Glass islands.** The bar floats in small groups of icons over a blurred copy of your desktop picture, and each panel grows out of the icon you click. Choose springy or calm movement and its speed, or turn it off.
- **Any side of the screen.** Right by default, or left, top or bottom.
- **The pill.** A small capsule at the top of your main screen that shows what is going on: a reminder that is due, a timer, a tool that is running, the song that is playing, the volume as you change it. Rest the mouse on it and it opens with buttons.
- **Timer.** Pick a length, and it counts down in the pill and makes a sound at the end.
- **A glance at the bar.** The time and date with a calendar, the weather of a place you choose, and how busy the processor and memory are, each on the bar itself.
- **Clipboard history.** The last texts you copied, once you turn it on. They stay in memory until Deck closes, and copies that a password manager marks as private are left out.
- **Twelve themes**, from colour gradients to matte patterns, each in light or dark, with your own accent colour on top. One takes its colours from your desktop picture.
- **Settings for each item.** Right-click it and choose Settings.
- **Follows you between PCs.** Choose a synced folder, such as Google Drive or OneDrive, and your look, notes and app settings go with you.

![Deck's appearance settings, showing the Ocean theme and the other colour themes](docs/images/settings.png)

## Add an app

Open **Settings > Apps** and choose a zip file or a folder. Try the two in [samples](samples) first.

The auto clicker, the mouse mover and other ready-made apps, such as a CAD and drawing viewer, are in [modules](modules). Deck adds its modules for you; you can turn off or remove any of them.

Deck looks for newer builds of your apps once a day and shows **Update to x.y.z** beside one that has one; see [modules](modules#versions-and-updates). `Deck.exe --add <zip, folder or app id>` opens the same add review from a command.

There are two kinds. A **panel** app is a web page inside Deck that can only save data, show notifications, open links or reach the internet if it says so first. A **window** app is an ordinary program with no such limits, so add one only if you trust where it came from.

## Signing in to GitHub

Public repositories can be read without signing in, but GitHub then allows only 60 requests an hour. To see private repositories or add issues, right-click **Sticky notes**, choose **Settings**, and pick one:

- **Browser** shows a code to type on GitHub's page. Deck gets access to **issues only**, and only in the repositories that you choose. (It is there when the version you use was built with a GitHub App.)
- **GitHub CLI** uses the login of the [`gh`](https://cli.github.com) command, if you have it. Deck asks it for the token when needed and does not save it.
- **Token** uses a [fine-grained token](https://github.com/settings/personal-access-tokens) that you paste. Give it only the repositories you want, with the **Issues** permission set to read and write.

To sign out, choose **None**. That deletes the sign-in made with the browser from this PC.

A note's repository name and any issue you have not sent yet are part of the note, so they are kept in your save folder.

## Privacy

Deck has no accounts, no advertising and no tracking. By itself it reaches the internet for three things: to look for a new version on GitHub, to read the issues of repositories that you put in a note, which includes keeping you signed in there, and to get the weather from [Open-Meteo](https://open-meteo.com/) once you choose a place, which sends that place to about a kilometre. The video downloader reaches GitHub to get yt-dlp, and the sites you download from, when you ask it to; its add-on for Edge talks only to Deck on your PC. Added apps say first which addresses they want.

## Where your files are

| What | Where |
|---|---|
| Notes, look and app settings | Your save folder (`Documents\Deck` unless you change it), with a working copy in `%LOCALAPPDATA%\Deck\data` |
| Added apps | `%LOCALAPPDATA%\Deck\apps`, on this PC only |
| Passwords and keys for apps | Windows Credential Manager, on this PC only |
| Pins, shortcuts, side and monitor choices | `%LOCALAPPDATA%\Deck\machine.json`, on this PC only |
| Your GitHub token | Windows Credential Manager, on this PC only. Deck sends it only to GitHub: `api.github.com`, and `github.com` to renew a sign-in made with the browser |
| The last issues seen in each repository, for when you are offline | `%LOCALAPPDATA%\Deck\github`, on this PC only |
| Where each note sits on screen | `%LOCALAPPDATA%\Deck\notes-layout.json`, on this PC only |
| yt-dlp, the list of downloads (never incognito ones) and the add-on for Edge | `%LOCALAPPDATA%\Deck\video-downloader`, on this PC only |
| Logs | `%LOCALAPPDATA%\Deck\logs` |

If two PCs change the same note, Deck keeps both as notes. For other files it keeps both versions in the save folder. If a settings file is damaged, Deck puts it aside and starts with defaults.

## Build it yourself

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Panel apps use Microsoft Edge WebView2, which is part of Windows 11 and most Windows 10 PCs.

```powershell
dotnet run --project src/Deck.App -c Release
```

A copy that you build does not update itself. To try changes without touching your own settings, give Deck a separate data folder:

```powershell
dotnet run --project src/Deck.App -- --data-folder C:\Temp\deck-test --sample-app
```

`--sample-app` adds a small app that uses every kind of setting. Run the tests with:

```powershell
dotnet test --solution Deck.slnx
```

Checks that need a real screen are in [docs/manual-checks.md](docs/manual-checks.md). To publish a version, or your own fork, see [docs/RELEASING.md](docs/RELEASING.md).

## Licence

[MIT](LICENSE). Deck also contains [software by others](THIRD-PARTY-NOTICES.md).

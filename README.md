# Deck

A Windows toolbar that waits at the edge of every monitor and slides out when you want it.

> Early development. The toolbar, pins, themes, settings, added apps, sticky notes, GitHub issue notes, auto clicker and mouse mover work.

![Deck's appearance settings, showing the Web theme and the other colour themes](docs/images/settings.png)

## What it does today

- **Opens from any monitor.** Rest the pointer on the screen edge, or press Ctrl+Alt+D. It is the same toolbar everywhere.
- **Stays out of the way.** Opening by mouse never takes keyboard focus. Pressing or dragging at the edge, such as on a scrollbar, does not open it, and neither does the mouse over a full-screen app.
- **Pins** programs, files, folders and links. Right-click an empty part of the bar to add one, or turn on **Keep open** and drag them in.
- **Sticky notes.** Plain notes, checklists and reminders that float on the desktop in seven colours. Search them in the panel, hide the ones you don't need, and get deleted ones back from the bin for 30 days.
- **GitHub issues on your desktop.** Tie a note to a repository to see its open issues with their labels, and add a new one without leaving what you are doing. Click an issue to open it in your browser.
- **Reminders** once or repeating, with snooze. Any you missed while the PC was off are waiting when Deck next starts.
- **Auto clicker.** Any mouse button, once or twice, from every 10 ms, at the pointer or a fixed point, until you stop it or after a set number.
- **Mouse mover.** Moves the pointer a little and back when the PC has not been used for a while. Choose the wait, movement, days and hours. It lets go as soon as you take the mouse.
- **One shortcut stops both:** Ctrl+Alt+S, which you can change. Neither starts without it, and both stop when Windows locks.
- **Apps you can add.** Make one yourself, or ask any AI to make one with [this guide](docs/BUILD_AN_APP.md). You see what an app asks for before it is added.
- **Eleven themes**, from colour gradients to matte patterns, each in light or dark, with your own accent colour on top.
- **Settings for each item.** Right-click it and choose Settings.
- **Follows you between PCs.** Choose a synced folder, such as Google Drive or OneDrive, and your look, notes and app settings go with you.

## Add an app

Open **Settings > Apps** and choose a zip file or a folder. Try the two in [samples](samples) first.

There are two kinds. A **panel** app is a web page inside Deck that can only save data, show notifications, open links or reach the internet if it says so first. A **window** app is an ordinary program with no such limits, so add one only if you trust where it came from.

## Build and run

Panel apps use Microsoft Edge WebView2, which is part of Windows 11 and most Windows 10 PCs.

You need Windows 11 or 10 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run --project src/Deck.App -c Release
```

Deck sits in the notification area and starts with Windows. You can turn that off under **Settings > Startup and files**.

To try changes without touching your own settings, give Deck a separate data folder:

```powershell
dotnet run --project src/Deck.App -- --data-folder C:\Temp\deck-test --sample-app
```

`--sample-app` adds a small app that uses every kind of setting.

## Tests

```powershell
dotnet test --solution Deck.slnx
```

Checks that need a real screen are listed in [docs/manual-checks.md](docs/manual-checks.md).

## Signing in to GitHub

Public repositories can be read without signing in, but GitHub then allows only 60 requests an hour. To see private repositories or add issues, right-click **Sticky notes**, choose **Settings**, and pick one:

- **GitHub CLI** uses the login of the [`gh`](https://cli.github.com) command, if you have it. Deck asks it for the token when needed and does not save it.
- **Token** uses a [fine-grained token](https://github.com/settings/personal-access-tokens) that you paste. Give it only the repositories you want, with the **Issues** permission set to read and write.

A note's repository name and any issue you have not sent yet are part of the note, so they are kept in your save folder.

## Where your files are

| What | Where |
|---|---|
| Notes, look and app settings | Your save folder (`Documents\Deck` unless you change it), with a working copy in `%LOCALAPPDATA%\Deck\data` |
| Added apps | `%LOCALAPPDATA%\Deck\apps`, on this PC only |
| Passwords and keys for apps | Windows Credential Manager, on this PC only |
| Pins, shortcuts, side and monitor choices | `%LOCALAPPDATA%\Deck\machine.json`, on this PC only |
| Your GitHub token | Windows Credential Manager, on this PC only. Deck sends it to `api.github.com` and nowhere else |
| The last issues seen in each repository, for when you are offline | `%LOCALAPPDATA%\Deck\github`, on this PC only |
| Where each note sits on screen | `%LOCALAPPDATA%\Deck\notes-layout.json`, on this PC only |
| Logs | `%LOCALAPPDATA%\Deck\logs` |

If two PCs change the same note, Deck keeps both as notes. For other files it keeps both versions in the save folder. If a settings file is damaged, Deck puts it aside and starts with defaults.

## Licence

[MIT](LICENSE)

# Deck: design

Status: approved. Date: 2026-12-23.

## Intent

Deck is a Windows toolbar that waits at the side of every monitor and slides out when wanted. It gathers small utilities, sticky notes and pinned apps in one place, and anyone can extend it, including people who ask an AI to write an app for them. It starts as a personal tool and is meant to be released publicly.

"One place that can keep growing, instead of scattered utilities" is our reading of the purpose, not a quoted requirement.

## Goals

- Opens from any monitor by mouse or keyboard, and starts with Windows.
- Never gets in the way of scrollbars, dragging or full-screen apps.
- Includes an auto clicker, mouse mover, sticky notes (including GitHub issue notes) and pinned apps.
- Lets people add, turn off and remove apps without rebuilding Deck.
- Gives every app its own settings, reached by right-clicking it.
- Keeps every personal choice in settings, with nothing personal in the code.

## Not in the first version

- An online app store.
- Importing existing Microsoft Sticky Notes.
- Closing, editing or commenting on GitHub issues. Clicking an issue opens it in the browser.
- macOS or Linux.

## It has failed if

- It opens when nobody wanted it, or steals keyboard focus while someone is typing.
- The auto clicker cannot be stopped.
- A note is lost because a synced folder was offline or changed on two PCs.

## Approaches considered

| Added apps open... | For | Against |
|---|---|---|
| In their own window only | Any language works; simplest | Feels separate from Deck |
| Inside the panel only | Consistent look; access can be limited | Must be a web page; no full desktop apps |
| **Both (recommended)** | Covers both; easy for AI tools to make | Two routes to build and test |

Platform: C# on .NET 10 with WPF, for direct control of windows, monitors and shortcuts. Electron was the alternative; it is heavier for something that always runs and still needs native code for edge detection.

## The toolbar

```
 screen edge
 |+------+-----------------------+
 || Keep |  Auto clicker         |
 || open |  Every [ 100 ] ms     |
 ||------|  Button [ Left  v ]   |
 || Tools|  Stop after [ never ] |
 || Notes|                       |
 ||------|  [ Start (3 s) ]      |
 || Pins |                       |
 ||  +   |                       |
 ||------|                       |
 || Gear |                       |
 |+------+-----------------------+
   strip    panel of the open app
```

- There is one toolbar with one state. It appears on whichever monitor called it.
- **Mouse:** opens after the pointer rests within 2 pixels of the chosen edge for 400 ms with no button held. This also works on an edge shared by two monitors, because passing across it does not count as resting.
- **Scrollbars:** the default side is right, which shares its edge with scrollbars. Pressing a mouse button at the edge, as when using a scrollbar, blocks opening until the pointer leaves the edge. Settings also offers limiting the trigger to part of the edge.
- **Opening by mouse never takes keyboard focus.** Clicking inside does.
- **Keyboard:** Ctrl+Alt+D opens it with focus on the monitor holding the pointer. Escape closes it.
- **Closing:** 400 ms after the pointer leaves, unless Keep open is on, a right-click menu is open or a field is being edited.
- **Full screen:** the mouse trigger is off on a monitor showing a full-screen app. The shortcut still works.
- It handles monitors being added, removed or scaled differently.
- A tray icon offers Open, Settings, Pause edge trigger and Exit.

## Right-click menu and app settings

Right-clicking any icon on the strip opens a menu for that app. The Menu key and Shift+F10 do the same.

```
 | Clicker | <- right-click
 +---------------------+
 | Open                |
 | Start clicking      |  the app's own options
 | Stop clicking       |
 |---------------------|
 | Settings...         |  this app's settings window
 | Hide from toolbar   |
 | Turn off            |
 | Remove...           |  added apps only
 +---------------------+
```

- **Settings...** opens a separate window for that app only. Changing one app never affects another.
- Every app's window has a common section (icon, optional shortcut to open it, reset to defaults) followed by the app's own settings. Added apps also show their version, author and permissions there.
- Built-in tools keep their defaults here: click timing and button, idle time and movement, note colour, font and GitHub refresh interval. A single sticky note's own options are on that note's right-click menu.
- Pinned items have a shorter menu: Open, Open file location, Settings..., Unpin. Their settings are name, icon, target and launch arguments.
- Deck's main Settings window keeps only Deck-wide choices. Its Apps page lists every app, opens the same per-app windows, and brings back hidden apps.

## Built-in tools

**Auto clicker.** Left, right or middle; single or double; interval from 10 ms; at the pointer or a fixed point; until stopped or after a set number of clicks. Starting from the panel counts down 3 seconds so it does not click Deck itself.

**Mouse mover.** After a chosen idle time, moves the pointer a few pixels and back. Any real mouse or keyboard use resets the wait. Its settings:

- Wait: fixed, or a random time between two limits.
- Movement: distance, direction or pattern, and speed, or "without visible movement", which only resets Windows' idle time.
- Optional extras after each move: a click or a scroll. Both are off by default.
- When it may run: days and hours, with a pause while on battery.
- Start by itself when Deck starts. Off by default.

Running programs or scripts on a timer is left out: that is a job for an added app.

**Both** show a visible running indicator, stop when Windows locks, and stop with one shortcut (default Ctrl+Alt+S). If that shortcut cannot be registered, neither tool will start until another is chosen. Windows does not let a normal program click inside programs running as administrator; Deck says so and does not ask for administrator rights.

**Pinned apps.** Programs, files, folders and links. Add from the menu on an empty part of the toolbar, or turn on Keep open and drag items in. Reorder by dragging. A missing target is shown as missing, not deleted.

## Sticky notes

Notes float on the desktop, with colour, size, optional always-on-top, and a searchable list in the panel. Closing a note hides it. Deleting moves it to a bin for 30 days.

- **Note:** text with basic formatting.
- **Checklist:** tick, reorder, hide completed.
- **Reminder:** a date and time, optional repeat, Windows notification with snooze. Anything missed while the PC was off appears at the next start.
- **GitHub:** tied to one repository. Lists open issues with labels, refreshes when shown and every 5 minutes, and adds an issue with title, description and labels. If sending fails, the draft is kept and the error shown. Cached issues are marked with their age when offline.

**GitHub sign-in:** use an existing GitHub CLI login after the user chooses it, or paste a fine-grained token. Pasted tokens go in Windows Credential Manager, never in the save folder or logs. Browser sign-in is added before public release because it needs Deck registered with GitHub.

## Added apps

Each app is a folder containing `deck.json`:

```json
{
  "manifestVersion": 1,
  "id": "com.example.timer",
  "name": "Timer",
  "version": "1.0.0",
  "author": "Example",
  "icon": "icon.png",
  "type": "panel",
  "entry": "index.html",
  "permissions": ["storage", "notifications"],
  "network": [],
  "actions": [
    { "id": "start", "label": "Start timer" }
  ],
  "settings": [
    { "key": "minutes", "label": "Length (minutes)", "type": "number", "default": 25, "min": 1 },
    { "key": "sound", "label": "Play a sound", "type": "toggle", "default": true }
  ]
}
```

- `panel` apps are web pages shown inside Deck through WebView2. Each has its own isolated origin. A small JavaScript bridge provides theme, storage, notifications and opening links. Only declared permissions work, and only hosts listed in `network` can be reached.
- `window` apps are programs that open their own window. They receive theme and data-folder details through environment variables. Clicking the icon again brings the window forward.
- `actions` adds options to the app's right-click menu. A `panel` app receives the choice through the bridge; a `window` app is started with `--deck-action <id>`.
- `settings` lists the app's settings, and Deck builds the window from it, so authors write no settings screen and every app matches the theme. Types: text, number, toggle, choice, colour, file, folder, shortcut and secret. Secrets go in Windows Credential Manager.
- `panel` apps read settings through the bridge and are told when one changes. `window` apps get the path of a settings file in an environment variable and can watch it. That file never contains secrets; the app requests those from Deck with a small command-line helper.
- Users add an app from a folder or zip in Settings. Deck validates it and shows its author, type and permissions, and it stays off until turned on. An update that asks for more permissions must be approved again.
- **Limit stated plainly to users:** a `window` app can do anything the user's account can. Deck cannot sandbox it.
- Removing an app asks separately whether to delete its data. Built-in tools can be hidden and restored.
- A crashing app shows an error in its panel and does not take Deck down.
- The repository includes one sample of each type and `docs/BUILD_AN_APP.md`, a self-contained guide to paste into any AI.

Built-in tools are native code using the same registration and Settings screens. They do not exercise the outside-app route, so the two samples are what test it.

## Settings and saved files

Deck's main Settings window covers colour theme (gradients, matte patterns and a web, all drawn by Deck, with no third-party artwork, logos or names), light or dark, accent colour, opacity, icon size, side, trigger delay and zone, monitors, shortcuts, startup, save folder, GitHub, apps, and pins. Changes apply immediately. A shortcut already in use is reported.

| Kept in the save folder | Kept only on this PC |
|---|---|
| Notes, appearance, each app's settings and data | Save-folder location, secrets, settings an app marks `"local": true`, monitors, side, shortcuts, startup, pins, installed apps, logs, GitHub token |

- New users get a normal local folder; anyone can choose another, including a synced one.
- Deck always writes to a local working copy first, then copies to the save folder when it is available. An offline drive never blocks startup or saving, and Settings shows the sync state.
- Each app's settings are their own file, so one damaged file cannot affect another app.
- Each note is its own file, written whole and then swapped in. If a note changed on two PCs, the newer stays and the other is kept as a conflict copy. Deletions are recorded so old copies do not return.
- Changing folder offers to copy existing data. It never deletes the old folder.

## Build order

Each stage is usable, tested, and gets its own plan.

1. Toolbar, tray, startup, main settings, right-click menu, per-app settings windows, saving, pinned apps.
2. Added apps: both types, declared actions and settings, samples, AI guide.
3. Auto clicker and mouse mover.
4. Sticky notes: note, checklist, reminder.
5. GitHub notes.
6. Public release: installer, updates, browser sign-in, README.
7. Launch: a blog post that gets people to try Deck, with real screenshots, a short demo, the install link and a walkthrough of asking an AI to build an app for it.

## Testing

Automated tests cover trigger rules, saving and conflicts, manifest checks, per-app settings, permissions, timing and GitHub error handling, with Windows calls behind interfaces. Real-screen checks cover two monitors, mixed scaling, scrollbars, full screen and focus.

## Left to the builder

Project layout, internal names, animation, icon choice and libraries. No library may need administrator rights at run time.

## To decide

- Licence: decided, MIT.
- Code signing. Without it, Windows warns people when they install Deck.

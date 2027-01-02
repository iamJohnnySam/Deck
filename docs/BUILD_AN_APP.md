# Build an app for Deck

A Deck app is a folder with a `deck.json` file and your own files. Nothing needs compiling. You can write it by hand, or give this page to any AI with a request such as:

> Read this guide and make a Deck app that shows the time in three cities. Give me the finished folder.

To try it, open Deck, then **Settings > Apps > From a folder...** and choose the folder that holds `deck.json`. To share it, zip that folder.

## Choose a type

| | `panel` | `window` |
|---|---|---|
| What it is | A web page (HTML, CSS, JavaScript) shown in Deck's side panel | Any program or script with its own window |
| What it can reach | Only what it asks for in `deck.json` | Anything the user can. Deck warns them before adding it |
| Choose it for | Almost everything | Things a web page cannot do |

Prefer `panel`. People can see what it may do, and it cannot do more.

A third type, `module`, runs inside Deck itself. It is for parts of Deck, such as the auto clicker, and needs a .NET build. See [Modules](#modules).

## A complete panel app

`deck.json`:

```json
{
  "manifestVersion": 1,
  "id": "com.example.counter",
  "name": "Counter",
  "version": "1.0.0",
  "author": "Your name",
  "type": "panel",
  "entry": "index.html",
  "permissions": ["storage"],
  "actions": [{ "id": "reset", "label": "Reset to zero" }],
  "settings": [{ "key": "step", "label": "Count by", "type": "number", "default": 1, "min": 1, "max": 100 }]
}
```

`index.html`:

```html
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <title>Counter</title>
  <style>
    body { margin: 0; font: 14px "Segoe UI", sans-serif; background: var(--deck-background); color: var(--deck-ink); }
    button { font: inherit; padding: 8px 18px; border: 0; border-radius: 6px; background: var(--deck-accent); color: var(--deck-on-accent); }
  </style>
</head>
<body>
  <h1 id="count">0</h1>
  <button id="add">Add</button>
  <script>
    let count = 0;
    const show = () => document.getElementById("count").textContent = count;
    const save = () => deck.storage.set("count", count);

    document.getElementById("add").onclick = async () => {
      count += await deck.settings.get("step");
      show();
      await save();
    };

    deck.onAction(async id => {
      if (id === "reset") { count = 0; show(); await save(); }
    });

    deck.storage.get("count").then(saved => { count = saved ?? 0; show(); });
  </script>
</body>
</html>
```

## deck.json

| Field | Needed | Rules |
|---|---|---|
| `manifestVersion` | Yes | `1` |
| `id` | Yes | Lowercase letters, digits, dots and hyphens, up to 64 characters. Use a name you own, such as `com.example.timer`. Never change it: updates and saved data depend on it |
| `name` | Yes | Up to 60 characters, and not `Deck` |
| `version` | Yes | Text, such as `1.0.0` |
| `author` | No | Up to 100 characters |
| `type` | Yes | `panel`, `window` or `module` |
| `entry` | Yes | The file to open: `.html` for a panel, `.exe` or `.cmd` for a window, `.dll` for a module |
| `icon` | No | `.png`, `.jpg` or `.ico` inside the folder. A square PNG of 96 pixels works well |
| `permissions` | No | Any of `storage`, `notifications`, `links`. See below |
| `network` | No | Host names a panel may reach, such as `["api.example.com"]`. Each one must be listed in full: no `*`, no `https://`, no IP address or `localhost` |
| `actions` | No | Up to 20 items for the right-click menu, each with an `id` and a `label` |
| `settings` | No | Up to 50 settings. Deck draws the settings window for you |

Paths use `/` and stay inside the folder. Deck lists every mistake when you add the app. Ids and keys inside `actions` and `settings` start with a letter and use letters, digits, hyphens and underscores.

### Permissions

| Permission | Allows |
|---|---|
| `storage` | `deck.storage` |
| `notifications` | `deck.notify` |
| `links` | `deck.openLink` |

Ask only for what you use. If an update asks for more, the user has to agree again.

### Settings

Each setting has a `key`, a `label`, a `type` and usually a `default`:

| Type | Value | Extra |
|---|---|---|
| `text` | Text | |
| `number` | Number | `min`, `max` |
| `toggle` | `true` or `false` | |
| `choice` | One of the texts in `choices` | `choices` is required |
| `colour` | Text such as `#1583B5` | |
| `file`, `folder` | A path as text. Only useful to a `window` app | |
| `shortcut` | Text such as `Ctrl+Alt+T`. Deck stores it but does not listen for it | |
| `secret` | A password or key, kept in Windows Credential Manager | No `default` |

Settings follow the user to their other PCs. Add `"local": true` to keep one on this PC, which suits file paths. Secrets always stay on this PC.

## Panel apps: `window.deck`

Deck adds `window.deck` before your code runs, so there is nothing to import. Every function that asks Deck for something returns a promise, which is rejected with a readable message when it is refused.

| Call | What it does |
|---|---|
| `deck.settings.get(key)` | One setting. `deck.settings.all()` gives them all, without secrets |
| `deck.settings.onChange((key, value) => ...)` | Runs when the user changes a setting. For a secret, `value` is `null`: read it again |
| `deck.secrets.get(key)` | A secret, or `null` when it is not set |
| `deck.storage.get(key)` | Saved data, or `null` |
| `deck.storage.set(key, value)` | Saves anything JSON can hold. The most in total is 1 MB |
| `deck.storage.remove(key)`, `deck.storage.keys()` | |
| `deck.notify(title, text)` | Shows a Windows notification. At most 10 a minute |
| `deck.openLink(address)` | Opens an `https` or `http` address in the user's browser |
| `deck.onAction(id => ...)` | Runs when the user picks one of your `actions`. Deck opens the app first if it is closed |
| `deck.theme()`, `deck.onThemeChange(theme => ...)` | A promise of the colours below, plus `mode`: `light` or `dark`. You rarely need it, because the CSS variables below are kept up to date for you |

### Colours

Use these CSS variables and your app matches every Deck theme, live: `--deck-background`, `--deck-sunken`, `--deck-ink`, `--deck-muted`, `--deck-line`, `--deck-accent`, `--deck-accent-ink` (accent-coloured text) and `--deck-on-accent` (text on an accent background). The page also gets `data-theme="light"` or `"dark"` on `<html>`.

### What a panel may not do

- Reach any address that is not in `network`. Only `https` and `wss` work.
- Load scripts from the internet. Put libraries inside your folder.
- Use `eval`, WebAssembly, service workers, frames, form submission, pop-up windows, downloads, the camera, the microphone, location or the clipboard.
- Keep data in cookies, `localStorage` or IndexedDB. They are cleared. Use `deck.storage`.

### Good to know

- The panel is about 340 pixels wide and as tall as the screen. Deck adds the title, the close button and a margin, so your page needs none. A longer page scrolls.
- Your page loads when it is first opened and keeps running while the panel is closed. After Deck restarts, it runs again only once the user opens it, so reminders wait until then.
- Timers slow down while the panel is closed, to as little as once a minute, and stop while the PC sleeps. Save the time when something ends and compare it with the clock. Do not count seconds.
- Changing a setting does not reload the page. Updating the app does. Save as you go, because nothing announces that the page is closing.
- Settings are changed by the user, in the window Deck makes: right-click the app, then **Settings...**. An app can read them but not change them. Until the user changes one, you get its default.
- An action picked while the app is closed waits until your code calls `deck.onAction`.
- Data in `deck.storage` also follows the user to their other PCs, but an open page is not told when it changes. If two PCs change it at the same time, Deck keeps a copy of both files and uses one.
- Styles and scripts may be inside the HTML or in their own files.
- Windows decides when a notification appears, for example during Do not disturb. Clicking one does nothing in your app.
- A server you call must allow requests from web pages (CORS).
- Deck connects directly, so apps that use the internet do not work on networks that require a proxy.

## Window apps

Deck starts `entry` in the app's folder and tells it what it needs through environment variables:

| Variable | What it holds |
|---|---|
| `DECK_APP_ID` | The app's `id` |
| `DECK_DATA_FOLDER` | A folder for your data. Files ending in `.json` follow the user to other PCs. They must hold valid JSON, or Deck sets them aside as damaged |
| `DECK_SETTINGS_FILE` | A JSON file with every setting except secrets. It is rewritten when the user changes one |
| `DECK_THEME`, `DECK_ACCENT` | `light` or `dark`, and a colour such as `#1583B5` |
| `DECK_EXE` | Deck itself. Run it with `--get-secret <key>` to read a secret from its output |
| `DECK_SECRETS` | Used by `--get-secret`. Leave it as it is |

- When the user picks an action, Deck starts `entry` with `--deck-action <id>`, even if the app is already open. Pass the action to the open copy yourself.
- Opening an app that is already running brings its window forward. For this to work, a `.cmd` file must wait for the program: do not use `start`.
- To use Python, PowerShell or anything else, start it from a `.cmd` file. Say in your app's description what the user has to install.
- Never write secrets to files or logs.

## Modules

A module is a .NET library that Deck loads into itself. Its panel sits in the toolbar like any other app, and it uses Deck's own parts, such as the settings window and the safe mouse tools. The auto clicker and the mouse mover in [modules](../modules) are modules, and are the best examples.

- **Full trust.** A module runs inside Deck with no limits. When someone adds one, Deck warns them and asks them to agree to "Run inside Deck, with no limits". The modules that come with Deck need no asking.
- **Built for one Deck.** A module is built against `Deck.dll` and `Deck.Core.dll`, and only that version of Deck loads it. Any other says the module was made for another Deck and leaves it off, while the rest of Deck carries on. Build it again for each release, with the same version (`-p:Version=1.2.3`).
- **One app.** The library holds one public class that implements `IDeckApp`, with one public constructor. Deck fills each of the constructor's parameters by type, from the app's own `AppDescriptor` (read from `deck.json`), `ToolServices`, `DeckPaths`, `Log`, and `AppCatalog`, which says when the app is turned off or removed. A parameter of any other type keeps the module off.
- **Its own files.** Deck reads the library and anything it needs from the module's folder into memory, so the files stay free to be updated or removed while Deck runs. Deck's own libraries are shared: do not bring copies of them.

To build one inside this repository, make a folder in `modules/` with `deck.json` and a project that holds only this:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <Import Project="../Module.props" />
  <PropertyGroup>
    <AssemblyName>Timer</AssemblyName>
  </PropertyGroup>
</Project>
```

[`Module.props`](../modules/Module.props) builds it against Deck, leaves out what Deck already has, and copies it into Deck's own build output, so that Deck run from there has it. Every module in `modules/` comes with Deck, which adds it for the user at start; a user who removes one does not get it back. A module elsewhere is added like any other app.

## Check before you share

1. Add the folder in Deck. It lists anything wrong with `deck.json`.
2. Look at it in a light and a dark theme.
3. Change each setting while the app is open, and use each action from the right-click menu.
4. Close Deck, start it again and check that your data is still there.
5. Zip the folder. An app may hold up to 2,000 files and 200 MB.

To update an app, raise `version` and add it again. Settings and data stay. To have everyone's Deck offer the update, list it in a builds list with `build/record-build.ps1` (see [modules](../modules/README.md#versions-and-updates)).

## Samples

- [`samples/timer`](../samples/timer): a panel app with settings, storage, actions and a notification.
- [`samples/hello-window`](../samples/hello-window): a window app in PowerShell with a setting, a secret and an action.

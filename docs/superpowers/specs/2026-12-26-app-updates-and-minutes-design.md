# App updates, the builds list, adding apps for someone, and meeting minutes

## Why

Apps added from a zip already survive Deck's own updates: they live in Deck's data folder, not its install folder. What is missing:
each app has to be updated by hand, nobody can see which versions were built, and an app can only be added by clicking through
Settings. The owner also wants a meeting minutes app.

## Decided with the owner

- A builds list in the repository, `modules/builds.json`, records every app's version. Deck reads it about once a day.
- When an installed app has a newer build, Settings, Apps shows **Update to x.y.z** beside it. Clicking it opens the same review as
  adding: "Update Viewer?", "Version 1.0.0 to 1.1.0", and what it asks for. Deck never updates an app by itself.
- `Deck.exe --add <zip, folder or app id>` opens that review in the running Deck. Nothing is agreed to without the person.
- A private app (the SharePoint one) is listed in a builds list of its own, such as a file on OneDrive. Settings takes extra lists.
- Meeting minutes: name a meeting, a date with start and end times or the full day, minutes with bold, italic, underline,
  strikethrough, bullets and headings, and images. Saved as markdown.

## Builds list

```json
{ "builds": [
  { "id": "io.github.iamjohnnysam.viewer", "name": "Viewer", "type": "window", "version": "1.0.0",
    "file": "https://github.com/iamJohnnySam/Deck/releases/download/viewer-1.0.0/Viewer.zip", "sha256": "<hex>" },
  { "id": "auto-clicker", "name": "Auto clicker", "type": "module", "version": "1.0.0", "deck": "0.11.0" }
] }
```

- `file` may be a web address or a path; a relative path is read from the list's own folder. An entry without `file` comes with
  Deck (the bundled modules) and is there only as a record.
- An entry with `file` must have `sha256`; a download that does not match is refused.
- A module entry has `deck`, the Deck version it was made for. Deck offers only module builds made for the running Deck.
- Versions compare as numbers, part by part (`1.10.0` is newer than `1.9.0`). One Deck cannot read stays out.
- `build/record-build.ps1` writes an entry from a zip (and the address it will be served from) or from a bundled module folder.
  Nobody edits the list by hand.
- Deck reads `https://raw.githubusercontent.com/<owner>/<repo>/main/modules/builds.json`, then each extra list, in order. For one
  id, the newest build across the lists wins.

## Adding for someone

- A second Deck started with `--add <value>` writes the request into the data folder and signals the running one, as it does today
  to open the toolbar. A value that names an existing file or folder becomes its full path first.
- The running Deck takes each request: a path opens the add review; anything else is an app id, looked up in the lists, downloaded,
  checked and then shown in the review. An id no list has is told in a notification.
- With no Deck running, the started one handles its own `--add` once it is up.

## Meeting minutes

- A module in `modules/meeting-minutes`. Its panel: meeting name, date, start and end time or "Full day", and **Start minutes**;
  below, the last 20 meetings, newest first, each opening its minutes.
- The minutes window has a formatting row (bold, italic, underline, strikethrough, bullets, heading, image) and the text. Pasting
  an image or choosing one puts it in. It saves itself a second after the last change, and when closed.
- Files go in a folder setting, by default `Documents\Meeting minutes`: `2026-12-26 Design review.md`, with its images in
  `2026-12-26 Design review files\image-1.png`. The same name on the same day gets ` (2)`.
- The file starts `# Design review` and `*26 December 2026, 10:00 to 11:00*` (or `*26 December 2026, full day*`), then the
  minutes. Bold is `**`, italic `*`, strikethrough `~~`, underline `<u>`, headings `##`, bullets `- ` indented two spaces a level,
  images `![](2026-12-26 Design review files/image-1.png)`. Deck reads back what it wrote; other markdown reads as plain text.

## Approaches considered

- Updates: Deck installing new versions by itself was set aside by the owner: an app's new version can ask for more, so the person
  sees the review. A release feed per app (like Deck's own Velopack feed) would need a release per app with more machinery than one
  list.
- Adding for someone: a silent "agree for me" switch was set aside; it would let anything that can start Deck add a program.
- Minutes in Sticky notes was set aside: notes have no date, images or markdown files.

## Left to the builder

Layout of the minutes window, wording of messages, what goes in the logs.

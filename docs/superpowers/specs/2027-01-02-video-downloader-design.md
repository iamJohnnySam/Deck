# Video downloader

Approved 2 January 2027.

## Why

To replace a separate video downloader program: a download should start from the page being watched, and Deck should do the rest.

## What it does

- **Edge add-on.** A Deck button, and "Download with Deck" on the right-click menu of a page, link or video. One click sends the address to Deck.
- **Finds videos on a page**, as Video DownloadHelper does (added 2 January 2027). While a page plays a video file or stream, the button counts what it found, and a click lists them to choose from. With nothing found, a click sends the page.
- **Panel.** A box for a link, a quality (Best, 1080p, 720p, 480p, Sound only) and a list with progress and Cancel, Retry, Play and Show in folder.
- **Detect** (added 2 January 2027) plays a page out of sight, catches the HLS and DASH streams and video files it asks for, and offers each with the qualities it really has and a file name. "Show the page" brings it into view for one that plays only after a click. A log says what was seen. An .m3u8 or .mpd address is read straight away.
- **Download turns to Detect** by itself when yt-dlp is refused or finds no video on a page. What is found takes the place of the failed download and keeps the folder that was chosen for it.
- **Detect lists a playlist**, to save all of it or one video. Its videos are not looked at one by one, so the qualities offered are upper limits.
- **Failures show the whole message** (added 2 January 2027): the address and what yt-dlp said, with a button to copy it. For an incognito download it is only on screen.
- **Playlists ask first:** this video, or all of them.
- **Defaults:** MP4, H.264 where there is a choice, 480p. Sound only is MP3. Quality and folder are settings.
- **Asks where to save each download** (added 2 January 2027), in Windows' own folder window, starting from Downloads or the folder in settings. Closing it cancels the download. A setting turns the question off.
- **Incognito downloads** (added 2 January 2027), from a tick in the panel and the add-on, its own menu item, and always from an InPrivate window. Deck never writes the link, title or folder to disk, yt-dlp keeps no cache, unfinished files go at once, and the download leaves the list when it ends. One that failed stays in the list, in memory only, so it can be tried again. The saved video is an ordinary file.

Not included: videos that need a sign-in, copy-protected services, Firefox, subtitles.

## Approaches

1. **A module, with yt-dlp doing the downloading and an unpacked Edge add-on (chosen).** Sits in the toolbar like the other modules. yt-dlp covers many sites and is kept up to date by its own project.
2. A window app. Would need its own window and could not show progress in the panel.
3. Only a box for links. Much less to build, but does not connect to the browser, which is the point.

## How it is made

- `modules/video-downloader`, which comes with Deck. Deck also offers modules its `AppCatalog` and `DeckPaths`, so that this one stops listening when it is turned off, removed or replaced, and keeps a test copy's files apart.
- **yt-dlp** is not part of Deck. The user presses a button to get it from yt-dlp's GitHub releases, and it is used only if it matches the published SHA-256. "Update yt-dlp" gets the newest again, as sites change often.
- **FFmpeg** must be on the PC. The panel says how to get it when it is not there. Node.js is used for YouTube when it is there.
- **The add-on** talks to Deck at `http://127.0.0.1:47653`, which only this PC can reach. Every request needs a random key that Deck makes on this PC and writes into its copy of the add-on, and must come from a browser extension. Web pages have neither. It can only ask for a download of an http or https address.
- **To find videos**, the add-on looks at the kind and address of what each page loads, which needs Edge's permission for all sites. It changes nothing, keeps the addresses in the browser's memory until the tab moves on, and sends one to Deck only when it is chosen. Pieces of a stream are left out, and the sizes of one stream are shown as one. No sign-in is sent.
- **Detecting** uses WebView2 in a window off the screen, with a private profile that is deleted afterwards and every permission, window, download and outside program refused. `StreamFinder` decides what is a video by kind and name, and knows no site, so it can change by itself. The page's referrer, browser name and cookies go with the stream to yt-dlp; the cookies are written to a file only while it runs, and never to the list. Streams are copied into the MP4, not encoded again.
- Unfinished files stay in Deck's folder until they are complete, so the video folder holds only whole videos.

## Plan

Each step has its tests in `tests/Deck.Modules.Tests`.

1. `VideoLink`, `YtDlpArguments`, `YtDlpOutput`, `VideoProbe`: what is asked of yt-dlp and what it answers.
2. `DownloadQueue`, `DownloadItem`: two at a time; ask, cancel, retry, and the list kept across restarts.
3. `YtDlpInstaller`: the download and its checksum.
4. `BrowserLink`, `EdgeAddOn`: the local address, the key, the add-on's files.
5. `VideoDownloader`, `VideoPanel.xaml`: the app and its panel.
6. A real download, the add-on in a real Edge, then Deck restarted with it.

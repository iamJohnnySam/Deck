# Remote access module: design

## Why

Someone wants to reach one of their PCs from another one, for example to copy files from a work PC to a home PC, with Deck's own module instead of installing a separate remote desktop program. The first need is files; a live screen and control come later. GitHub issue #24 has the wider idea.

## Goals

- **Step 1 (this plan):** from one PC, browse the folders another PC shares and pull files from it, or push files to it, through a WebRTC link.
- **Step 2:** see the other PC's screen.
- **Step 3:** control it with mouse and keyboard.

Each step works on its own and ships on its own.

## Non-goals

- Reaching a PC that has no Deck, or a phone.
- Getting past the Windows lock screen, or waking a sleeping PC.
- More than one person connected to a PC at a time.

## Anti-goals

- Anyone without the shared passphrase connecting, or reading what passes between the PCs. That includes GitHub and the TURN service.
- A PC sharing anything it was not told to share: only the folders listed in its settings, and nothing above them.
- Accepting connections while the module is switched off.

## Constraints

- A module in `modules/remote-access`, built like `modules/meeting-minutes`: AppKind Module, UI built in code (no XAML), settings in `deck.json`, recorded in `modules/builds.json`.
- No new libraries. WebRTC runs in the WebView2 that Deck already ships. Encryption uses .NET's own classes.
- Deck's repository is public: no names of people, companies or places in code, tests or docs.
- Low-spec PCs: nothing runs while the module is off. When it is on, it only polls GitHub, once every 5 seconds.

## Approaches

The WebRTC link needs two things around it: a way for the PCs to exchange their connection details, and a relay for networks where a direct link fails. A STUN test from the first PC this is for showed a different public port for each server it talked to. With that kind of router, a direct link from outside usually fails, so a relay is needed.

The other ways considered were a mailbox in a private GitHub repository for the files themselves (simple, but slow and no screen later), and a relay on the home PC (no third party, but an open port on the home router). The choice was WebRTC with a TURN relay. Cloudflare's TURN service was picked first, then dropped because it needs a payment card; any TURN service with a user name and password is used instead.

## Design

### Settings (`deck.json`), on each PC

| Setting | Type | What it is |
|---|---|---|
| `name` | text, local | This PC's name as the other PC shows it. Default: the computer name. |
| `passphrase` | secret | The same on both PCs. Nothing connects without it. |
| `github-token` | secret | A GitHub fine-grained token with Issues read and write on one private repository. |
| `repository` | text | That repository, `owner/name`. |
| `turn-url` | text | The TURN server, for example `turn:relay1.expressturn.com:3478`. Only on the PC that connects. |
| `turn-username` | text | Its user name. |
| `turn-password` | secret | Its password. |
| `shared` | text, local | The folders this PC shares, separated by `;` (Deck has no folder-list setting). Empty: it shares nothing. |
| `allow-push` | yes/no, local | Whether the other PC may write into the shared folders. Default no. |

The setup steps, written for a person, go in `modules/remote-access/README.md`: make the private repository, the GitHub token and a TURN account, then fill in the settings on both PCs.

### Switching it on

The panel has an **Accept connections** switch, off by default, remembered across restarts. While it is on, Deck shows a mark in the pill, and a second mark while someone is connected.

### Finding each other: GitHub

- The repository has one open issue per PC, titled with that PC's name, made by the module when it is first switched on.
- To connect, a PC posts a comment on the other PC's issue. Each comment is one message: a WebRTC offer, answer or ICE candidates.
- Every message is encrypted and signed with AES-GCM, using a key derived from the passphrase with PBKDF2 (SHA-256, 600,000 rounds, the repository name as salt). A message that does not decrypt is ignored. Each message has a time and a random id; one older than 2 minutes, or one seen before, is ignored.
- Because the offer and answer carry WebRTC's DTLS fingerprints and only someone with the passphrase can make them, the link that follows is with the right PC. GitHub sees only encrypted text.
- The module deletes its messages once the link is up.

### The relay: a TURN service

Only the PC that connects needs the relay settings: a TURN address, user name and password from any TURN service. It puts them, with public STUN servers (`stun:stun.l.google.com:19302`, `stun:stun.cloudflare.com:3478`), into the `iceServers` it uses, and sends them inside its encrypted offer so the other PC uses the same ones. A PC that only accepts connections needs just the passphrase, the GitHub token and the repository. WebRTC tries a direct link first and uses the relay only when it has to.

Cloudflare's TURN service needs a payment card, which was ruled out. ExpressTURN's free plan (1,000 GB a month, a fixed user name and password) is the suggested service; Metered's free Open Relay (20 GB a month) also fits. With no relay set, the module still tries a direct link.

### The link: WebView2

- A hidden WebView2 per connection runs a small page (shipped with the module) that holds the `RTCPeerConnection` and one data channel. The C# side talks to it with `PostWebMessageAsJson` and `WebMessageReceived`. The page does no file work itself.
- Messages on the data channel are JSON requests and answers, plus file chunks of 64 KB.

### Files

- **Browse:** the connecting PC asks for a folder and gets its entries back: name, folder or file, size and time changed. The top level is the list of shared folders, shown by their own names.
- **Pull:** the connecting PC asks for a file and gets it in chunks, with its SHA-256 at the end. It saves to a part file and renames it once the hash matches. Its panel shows progress and has **Cancel**.
- **Push:** the same the other way, only when the other PC has `allow-push` on.
- **Every path is checked on the PC that shares it:** it must resolve, after `Path.GetFullPath` and following links, to inside one of the shared folders. Anything else gets a refusal and is written to Deck's log.

### The window

**Connect...** on the panel opens a window: a list of the other PCs (the issues in the repository, except this PC's own), and once connected, a two-column file browser with **Pull** and **Push** buttons and a transfer list. Pulled files go to a folder chosen in the window, by default Downloads.

## Later steps

- **Step 2, screen:** the shared PC captures its screen with Windows' own capture API and sends it as a video track into the same peer connection.
- **Step 3, control:** mouse and keyboard events go over the data channel and are replayed with `SendInput`, only when the shared PC has a setting for it on.

## Left to the builder

- How the hidden WebView2 is made inside a module's load context. Deck's `PanelBrowser` may help. If that cannot work, say so before building anything else.
- How the panel, window and transfer list look, following Deck's other modules.
- How the module's tests fake GitHub and the other PC. The page itself is tested by running two connections on one PC.

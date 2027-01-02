# Remote access

Reach another PC that runs Deck, browse the folders it shares, and pull files from it or push files to it. The PCs find each other through a private GitHub repository, then talk directly over WebRTC, through a TURN relay when a direct link cannot be made. Everything between them is encrypted with a passphrase only you know: GitHub and the relay see nothing they can read.

## Set it up once

1. **A private repository.** On GitHub, make a new repository and choose **Private**. It stays empty apart from one issue per PC, which Deck makes.
2. **A GitHub token.** Open **Settings > Developer settings > Personal access tokens > Fine-grained tokens > Generate new token**. Under **Repository access** choose **Only select repositories** and pick that repository. Under **Permissions > Repository permissions**, set **Issues** to **Read and write**. Copy the token.
3. **A passphrase.** Make up a long one. The same passphrase goes on both PCs, and nothing connects without it.
4. **A relay, for the PC you connect from.** Make a free account with a TURN service, for example ExpressTURN (1,000 GB a month free). Its dashboard shows a server such as `turn:relay1.expressturn.com:3478`, a user name and a password. The PC you connect to does not need these.

## On each PC

In Deck, open **Settings > Apps > Remote access** and fill in:

- **This PC's name**, or leave it empty for the computer's name.
- **Passphrase**, **GitHub token** and **Private GitHub repository** (`owner/name`): the same on both PCs.
- **Folders to share**: the folders the other PC may see, separated by `;`. Empty shares nothing. Links inside them are not followed.
- **Let the other PC put files in shared folders**: off unless you want to push files to this PC.
- **TURN server**, **user name** and **password**: only on the PC you connect from.

## Using it

- On the PC you want to reach, open the panel and tick **Accept connections**. Deck then looks for connections every 5 seconds, and Windows must stay unlocked and awake. Untick it when you are done.
- On the other PC, open the panel and choose **Connect...**. Pick the PC, **Connect**, open a folder with a double-click, and **Pull** the files you select. Pulled files go to Downloads unless you change it, and never replace a file that is there. **Push...** sends files into the folder you have open, when the other PC allows it.

WebRTC tries a direct link first and uses the relay only when it must. A relay counts the data that passes through it against your plan.

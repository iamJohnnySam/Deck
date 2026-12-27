# Releasing Deck

## A new version

1. Write what changed in `docs/releases/v1.2.3.md`. People see it on the release page.
1. Run `./build/record-build.ps1` so [modules/builds.json](../modules/builds.json) has the modules at this version, and commit it.
2. Go through [manual-checks.md](manual-checks.md).
3. Push a tag with the same name:

   ```powershell
   git tag v1.2.3
   git push origin v1.2.3
   ```

The [release workflow](../.github/workflows/release.yml) runs the tests, builds the setup program and the update files, and publishes them. Installed copies find the new version within a day. The version number comes from the tag. Between releases it is in [Directory.Build.props](../Directory.Build.props), which gives Deck and its modules the same one.

If the workflow stops while it publishes, a draft release can be left behind. Delete that draft on the releases page, and then run the workflow again.

To build the same files on your own PC, without publishing them:

```powershell
./build/package.ps1 -Version 1.2.3
```

They are put in `artifacts/release`. To try an update between two of them, install the older one and start it with `--data-folder <test folder> --update-source <folder with the newer files>`.

## Signing in with a browser

Deck offers this only when it is built with the id of a GitHub App. The app belongs to whoever publishes Deck, and is made once:

1. On GitHub, open **Settings > Developer settings > GitHub Apps > New GitHub App**.
2. Give it a name that nobody else uses, and the repository's address as its homepage.
3. Under **Webhook**, clear **Active**.
4. Select **Enable Device Flow**. Leave **Expire user authorization tokens** on.
5. Under **Repository permissions**, set **Issues** to **Read and write**. Leave everything else as it is.
6. Under **Where can this GitHub App be installed**, choose **Any account**, and create it.
7. In the Deck repository, open **Settings > Secrets and variables > Actions > Variables** and add:
   - `DECK_GITHUB_CLIENT_ID`: the app's **Client ID**. It is public, not a secret. Do not make a client secret; Deck does not need one.
   - `DECK_GITHUB_APP_NAME`: the last part of the app's address, `github.com/apps/<this part>`.

The next release has the choice **Browser** under **GitHub sign-in**.

## A fork

- The release workflow makes Deck look for updates in your repository. For other builds, set `DeckRepository` in `Directory.Build.props`.
- Change `--packId` in `build/package.ps1`, so that your version and this one can be installed side by side. Never call it `Deck`: removing the program deletes its folder in `%LOCALAPPDATA%`, and the folder with that name holds the user's notes.

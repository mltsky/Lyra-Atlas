# Maintainers: publishing the repository

## Create the private repository and push

```powershell
cd htpc-player
git init -b main            # skip if the folder already has a .git
git add .
git commit -m "HTPC Player 1.0.0"
git tag v1.0.0
gh auth login               # once
gh repo create htpc-player --private --source . --remote origin --push
git push origin v1.0.0
```

(Without the GitHub CLI: create an empty private repository on github.com, then `git remote add origin <url>`, `git push -u origin main`, `git push origin v1.0.0`.)

## Releases (automatic)

Pushing a tag like `v1.0.0` runs `.github/workflows/release.yml` on a Windows runner: it builds the app, the plugin and the installer and attaches `HtpcPlayer-Setup-1.0.0.exe` and `mb_HtpcBridge.dll` to a GitHub Release. You can also run it by hand from the *Actions* tab to get the artifacts without a release.

## Documentation site (GitHub Pages)

1. Repository → **Settings → Pages**.
2. Source: **Deploy from a branch**, branch `main`, folder `/docs`.
3. The site appears at `https://<user>.github.io/htpc-player/`.

**Private repositories:** GitHub Pages for a private repository requires a paid plan (GitHub Pro, Team or Enterprise Cloud), and the site is then public unless you use an Enterprise Cloud organization with private Pages. On a free plan the docs are still readable in the repository itself (every `.md` renders on github.com), and Pages can be switched on when the repository goes public.

## Releasing a new version

1. Change the version (see [Building](building.md) → Project notes) and add a section to `CHANGELOG.md`.
2. Commit, `git tag vX.Y.Z`, push the tag.

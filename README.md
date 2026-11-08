# HTPC Player

A console-style, controller-friendly music player front end for **MusicBee** on Windows.
It has a big "Now Playing" screen with synced lyrics, a full library browser, a playing queue, artist biographies and image galleries, themes, and a compact **mini player** — all usable from a gamepad, a keyboard or a mouse.

It has two parts:

| Part | What it is |
|---|---|
| **HTPC Player** (`app/`) | The WPF (.NET 8) application you look at and control. |
| **HTPC Bridge** (`plugin/`) | A small MusicBee plugin that exposes MusicBee (playback, library, queue, tags) to the app over a local WebSocket. |

The app does **not** play audio itself — MusicBee does. The app is the interface.

**Version 1.0.0**

## Install

1. Download `HtpcPlayer-Setup-1.0.0.exe` from the repository's **Releases** page (or build it, see [docs/building.md](docs/building.md)).
2. Run it. Keep **HTPC Bridge (MusicBee plugin)** ticked and point the installer at your MusicBee folder. Close MusicBee first.
3. Start MusicBee → *Edit → Preferences → Plugins* → enable **HTPC Bridge**. Restart MusicBee if asked.
4. Start **HTPC Player**. It finds the plugin on its own — no token to copy.

Full walkthrough: [docs/getting-started.md](docs/getting-started.md).

## Documentation

Everything is in [`docs/`](docs/index.md):

- [Getting started](docs/getting-started.md)
- [Using the player](docs/using-the-player.md) — screens, library, queue, lyrics, artist panels
- [Controls](docs/controls.md) — keyboard and gamepad defaults, hold gestures
- [Settings](docs/settings.md)
- [Mini player](docs/mini-player.md)
- [The MusicBee plugin and its protocol](docs/plugin.md)
- [Troubleshooting](docs/troubleshooting.md)
- [Building from source](docs/building.md)
- [Privacy and network use](docs/privacy.md)

The app is available in English, Portuguese (Brazil) and Spanish. The development history up to this release is kept in Portuguese in [CHANGELOG.md](CHANGELOG.md).

## Repository layout

```
app/         HTPC Player (WPF, .NET 8)
plugin/      HTPC Bridge (MusicBee plugin, .NET Framework 4.8)
installer/   Inno Setup script for the Windows installer
docs/        Documentation (also the GitHub Pages site)
build.ps1    Builds app + plugin + installer
```

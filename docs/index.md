---
title: HTPC Player
---
# HTPC Player 1.0

A console-style, controller-friendly front end for **MusicBee**. MusicBee plays the music; HTPC Player is what you see and hold the controller for.

## Start here

1. [Getting started](getting-started.md) — install, connect, first run
2. [Using the player](using-the-player.md) — every screen explained
3. [Controls](controls.md) — keyboard and gamepad
4. [Settings](settings.md) — what each group of settings does

## Reference

- [Mini player](mini-player.md)
- [Add-ons: themes, sound packs, icon packs, plugins](addons.md) · [Writing plugins](writing-plugins.md)
- [The MusicBee plugin and its protocol](plugin.md)
- [Troubleshooting](troubleshooting.md)
- [Privacy and network use](privacy.md)
- [Building from source](building.md) · [Publishing the repository](maintainers.md)

## How it fits together

```
 MusicBee  ──(HTPC Bridge plugin)──  ws://127.0.0.1:8765  ──  HTPC Player
 (plays audio, owns the library)      local only, token               (the interface)
```

The plugin runs inside MusicBee and listens **only on your own computer**. The app connects to it, shows what is playing, and sends commands (play, seek, queue, rate, edit tags…). Settings, covers, the artist cache and the saved galleries live in `%AppData%\HtpcPlayer`.

---
title: Lyra
---
# Lyra

A music player for Windows with three faces — a full-screen **TV mode** for the couch and the controller, a **desktop mode** for the mouse, and a small **mini player** — plus **Atlas**, its twin for movies and shows, and **Lyra Remote** for Android. It plays music with its own engine and library (the **standalone** mode, the default), or acts as a front end for **MusicBee** (the **MusicBee** mode). Your MusicBee library can be [brought into the player's own](standalone.md), with all its tags, ratings, play counts and playlists.

## Start here

1. [Getting started](getting-started.md) — install, connect, first run
2. [Using the player](using-the-player.md) — every screen explained
3. [Controls](controls.md) — keyboard and gamepad
4. [Settings](settings.md) — what each group of settings does

## Reference

- [Feature guide](features.md) — every feature by what you want to do · [The library](library.md) · [Tools](tools.md) · [Listening](listening.md) · [Sound](sound.md)

- [The standalone player and the MusicBee mode](standalone.md) — the player's own library, music folders, importing and syncing MusicBee
- [Tags and files](tagging.md) — remove unwanted tags, tidy-ups, MusicBrainz, renaming and moving files from a pattern (Mp3tag style), the new music folder
- [Soundtrack files](soundtrack-files.md) — the `soundtrack.json` kept in each soundtrack album's folder (game, movie or show, franchise, art), and how other programs can read or import it
- [Command-line arguments](command-line.md) — every argument (show, hide, the mini player, bring to this desktop, start hidden in the tray...)
- [Integration](integration.md) — for other apps (Game Bar, launchers): process names, starting hidden in the tray, command line, the control API, what the 2.0.0 rename changed
- [Control API](control-api.md) — what's playing (with volume and favorite) and every control, for Game Bar widgets, Stream Deck and scripts
- [Videos, DVDs and Atlas](videos.md) — music videos, live performances and DVDs in the player; movies, TV shows and anime in **Atlas**
- [Mini player](mini-player.md)
- [Desktop mode](desktop-mode.md)
- [Quick search](quick-search.md) — a search bar over everything, from a shortcut, with `\a` `\r` `\t` `\w` `\f` `\c` filters
- [Open with Lyra](open-with.md) — play songs, folders and playlists from Explorer
- [Lyra Remote (Android)](control-api.md#phone-remote) — the phone app: browse, play, the queue, playlists, lyrics (and editing them), downloads
- [Add-ons: themes, sound packs, icon packs, plugins](addons.md) · [Writing plugins](writing-plugins.md)
- [The MusicBee plugin and its protocol](plugin.md)
- [Troubleshooting](troubleshooting.md)
- [Privacy and network use](privacy.md)
- [Building from source](building.md) · [Publishing the repository](maintainers.md) · [Design conventions](design-conventions.md)

## How it fits together

In the standalone mode everything happens inside the app (VLC plays, TagLib# reads the tags, the library is in `%AppData%\HtpcPlayer\library`). In the MusicBee mode:

```
 MusicBee  ──(HTPC Bridge plugin)──  ws://127.0.0.1:8765  ──  Lyra
 (plays audio, owns the library)      local only, token               (the interface)
```

The plugin runs inside MusicBee and listens **only on your own computer**. The app connects to it, shows what is playing, and sends commands (play, seek, queue, rate, edit tags…). Settings, covers, the artist cache and the saved galleries live in `%AppData%\HtpcPlayer`.

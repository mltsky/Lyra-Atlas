# Lyra and Atlas

A music player for Windows with three faces, made to be used from the couch, the desk or the corner of the screen:

- **TV mode** — full screen, for a gamepad (or keyboard, or mouse): a big *Now Playing* with synced lyrics, a library
  browser built around **Modern**, **Classical** (composers, works, periods) and **Soundtracks** (games, films, shows and
  their franchises), the queue, artist biographies and galleries, themes.
- **Desktop mode** — a normal window for the mouse, in the style of foobar2000's Eole: a wall of covers that opens each
  album in its own colors, filter tabs for any tag, the queue and editable playlists, tag editing, an equalizer, a
  visualizer, booklets.
- **Mini player** — a small floating card with Now Playing, the library, the queue, lyrics and even music videos.

**Atlas** is the same app built for movies, TV shows, anime and DVDs (a Kodi-style library, VLC playback). **Lyra
Remote** is its Android app: browse and play the PC's library, the queue, playlists, lyrics (and editing them), and
downloads for listening away from home.

![Desktop mode: Now Playing](docs/screenshots/now-playing.png)

![Desktop mode: the library, with an album open](docs/screenshots/library.png)

![Desktop mode views:](dekstop%20mode%20views.jpg)

![Mini mode views:](/mini%20mode%20views.png)

![TV mode views:](/TV%20Mode%20Views.gif)

**Version 2.36.0**

## Highlights

- **Its own engine and library** (VLC or the app's own WASAPI / ASIO output, TagLib# for tags) — or, in the MusicBee mode,
  a front end for MusicBee. MusicBee's library can be imported with its tags, ratings, play counts and playlists.
- **Lyrics:** synced (line by line and word by word), found online or beside the songs, synced by hand in the app, and
  **romanized** (Japanese, Korean, Chinese, Russian…) under each line or on their own, in every mode.
- **Classical and soundtracks done properly:** works and movements, composers' periods, conductors and orchestras;
  games, films and shows with their franchises and artwork.
- **Tags and files:** MusicBrainz look-ups, cleaning and moving files from a pattern (Mp3tag style), moving them back,
  a review screen for new music (the category you choose is the one used), booklets. Albums already in the library can
  have their **tags looked up again** in the same review screen.
- **Removing albums** in every mode: move them to a folder, delete them (held for 7 days, then the Recycle Bin) or hide
  them from the library — each one can be undone from the activity card or *Removed albums*.
- **Genres:** an optional **Genres** tab in TV mode's Modern library, browsed main genre › sub-genre like the desktop
  filters; album pages show the main and secondary genres.
- **Quick search** from anywhere in Windows (`Ctrl+Alt+Space`), with `\a` artists, `\r` releases, `\t` tracks, `\w`
  works, `\f` franchises and `\c` classical filters.
- **Open with Lyra** in Explorer for songs, folders and playlists.
- **Videos:** music videos (YouTube or your own), concerts and DVDs beside the music; Atlas for everything else. A
  video playing behind the desktop window can be brought back or closed from its icon (or with a controller), and videos
  and DVDs show in the taskbar and Alt+Tab previews.
- **Desktop mode niceties:** `Ctrl +` / `Ctrl −` (or `Ctrl` + wheel) make the covers and posters bigger or smaller,
  `Ctrl 0` puts them back; frosted descriptions for artists, genres, periods and soundtrack kinds on hover; fades and
  slides throughout.
- **Light on memory:** pictures are let go of when nothing shows them, the app is compacted when hidden, and songs can
  be read into memory ahead of playback for slow drives.
- **Control from anywhere:** a control API for Stream Deck, Game Bar widgets and scripts; the Android remote; the
  taskbar's song card and buttons; Windows' media controls.
- English, Portuguese (Brazil) and Spanish.

## Install

1. Download `Lyra-Atlas-Setup-<version>.exe` from the repository's **Releases** page (or build it, see
   [docs/building.md](docs/building.md)).
2. Run it. Choose Atlas and the MusicBee plugin only if you want them.
3. Start **Lyra** and add your music folders (*Settings › Player and library › Your music*).

Full walkthrough: [docs/getting-started.md](docs/getting-started.md).

## Documentation

Everything is in [`docs/`](docs/index.md):

- [Getting started](docs/getting-started.md) · [Using the player](docs/using-the-player.md) · [Controls](docs/controls.md) · [Settings](docs/settings.md)
- [Desktop mode](docs/desktop-mode.md) · [Mini player](docs/mini-player.md) · [Quick search](docs/quick-search.md) · [Open with Lyra](docs/open-with.md)
- [The standalone player and the MusicBee mode](docs/standalone.md) · [Tags and files](docs/tagging.md) · [Soundtrack files](docs/soundtrack-files.md)
- [Videos, DVDs and Atlas](docs/videos.md)
- [Command line](docs/command-line.md) · [Control API and the phone remote](docs/control-api.md) · [Integration](docs/integration.md)
- [Add-ons: themes, sound packs, icon packs, plugins](docs/addons.md) · [Writing plugins](docs/writing-plugins.md)
- [Troubleshooting](docs/troubleshooting.md) · [Privacy and network use](docs/privacy.md)
- [Building from source](docs/building.md) · [Design conventions](docs/design-conventions.md)

What changed in each version: [CHANGELOG.md](CHANGELOG.md) (the older entries are in Portuguese).

## Repository layout

```
app/         Lyra and Atlas (WPF, .NET 8): the TV mode, the desktop mode, the mini player, the engine (app/Core/Local)
plugin/      HTPC Bridge (MusicBee plugin, .NET Framework 4.8)
shared/      Video code (shared/Video: video library, information sites, VLC player, folder browser)
installer/   Inno Setup script for the Windows installer
docs/        Documentation (also the GitHub Pages site)
tools/       Helper scripts
build.ps1    Builds the apps, the plugin and the installer
```

The Android remote (Lyra Remote) is a separate Android Studio project (`htpc-remote-android-<version>.zip`); its own
`README.md` says how to build it and pair it.

## License note (video)

The video player uses VLC through LibVLCSharp. DVD playback needs VLC's GPL plugins (libdvdnav, libdvdread), which come
from the `VideoLAN.LibVLC.Windows.GPL` package, so builds that include them must be distributed under the terms of the
GPL.

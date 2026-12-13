# Lyra and Atlas

A music player for Windows made to be used from the couch, the desk or the corner of the screen — a full-screen TV
mode for a gamepad, a desktop window for the mouse, and a mini player — with its own library, synced lyrics, tags from
MusicBrainz, classical and soundtrack libraries done properly, videos and DVDs.

**Atlas** is the same app built for films, TV shows, anime and DVDs. **Lyra Remote**, the Android app, comes with
Lyra.

![Desktop mode: the library, with an album open](docs/screenshots/library.png)

![Desktop mode: Now Playing](docs/screenshots/now-playing.png)

![Desktop mode: views](docs/screenshots/dekstop%20mode%20views.jpg)

![Mini mode: views](docs/screenshots/mini%20mode%20views.png)

![TV mode: views](docs/screenshots/TV%20Mode%20Views.gif)

**Version 2.38.0**

## Lyra: features

### Three ways to use it
- **TV mode** — full screen, for a gamepad, a keyboard or a mouse: a big *Now Playing* with synced lyrics, the library
  by artists, albums and songs, the queue, artist biographies and photo galleries, an on-screen keyboard.
- **Desktop mode** — a normal window: a wall of covers that opens each album in its own colors, filter tabs for any tag,
  the queue and playlists, tag editing, an equalizer, a visualizer. `Ctrl +` / `Ctrl −` resize the covers.
- **Mini player** — a small floating card with Now Playing, the library, the queue, lyrics and music videos.
- **Quick search** from anywhere in Windows (`Ctrl+Alt+Space`), and **Open with Lyra** in Explorer.

### The library
- **Its own player and library**, or a front end for **MusicBee** — and with *Hide MusicBee*, no trace of it.
- **Categories:** **Modern**, **Classical** (composers; works in their own shape — a symphony's movements, a Passion's parts and numbers, an opera's acts and numbers;
  periods, kinds of work, conductors and orchestras) and
  **Soundtracks** (games, films and shows, grouped by franchise, with their artwork). Each folder can belong to one.
- **Genres and sub-genres:** a tree of genres (Rock › Alternative Rock › Shoegaze…), guessed from their names or set by
  hand, in the desktop filters and an optional Genres tab in TV mode; album pages show the main and secondary genres.
- **How albums are separated:** the same title and artist is one album, unless you choose to keep apart the media they
  came from (a CD and a vinyl rip), their release type (an album and its EP), their edition (each year's reissue) or
  their folder.
- **Import from other players:** MusicBee, iTunes / Apple Music, MediaMonkey, Clementine, Strawberry, Kodi, Jellyfin /
  Emby, Plex and playlist files — tags, ratings, play counts and playlists.
- **Booklets:** an album's scans and PDFs, page by page.
- **Removing albums** in every mode: moved out, deleted after 7 days, or hidden — each one undoable.

### New music and tags
- **Scan for new music** in a new-music folder (or drop files on the window), and **review it before it's added**:
  its MusicBrainz match, tags, cover and category, all editable.
- **Automatic tags from MusicBrainz** (releases, works, original years, release types), and soundtracks' details from
  their own sites.
- **Clean-up of tags:** spellings and capitalization, genres written in different ways joined into one, Latin names
  translated, romanized and translated tags for names in other scripts.
- **Organizing, your way:** files moved into folders from a pattern you write (Mp3tag style), per category; every move
  can be undone. Albums already in the library can have their tags looked up again.

### Lyrics
- **Synced lyrics downloaded by themselves** (line by line and word by word) from LRCLIB, NetEase, Musixmatch, QQ
  Music and others, or found beside the songs.
- **Syncing and editing:** sync plain lyrics by hand while the song plays, shift lines, edit them in the desktop
  editor or on the phone; share them on LRCLIB.
- **Automatic romanization** (Japanese, Korean, Chinese, Russian…) under each line or on its own, in every mode, and
  editable.

### Videos
- **YouTube music videos** for the song playing (the best match, or the top 3 to choose from), in the app. It comes
  with Lyra as a plugin, and as its own `.lyraplugin` to keep (removed, it can be installed again).
- **A video library** beside the music: your own music videos, live performances, concerts and DVDs, **linked to their
  songs** (by hand or automatically: a saved video becomes the song's music video) and **to their albums**.
- **DVD playback** with their menus, titles and chapters; **chapters can be renamed** (a concert DVD's songs).
- Videos and DVDs in the taskbar and Alt+Tab previews, with Stop.

### Sound
- VLC's output, or the app's own: **WASAPI shared or exclusive, ASIO**, DirectSound; each song at its own sample rate,
  SoX resampling, upmix to 5.1 / 7.1, **ReplayGain**, cross-fades, an equalizer with presets per album, songs read into
  memory ahead of time for slow drives.

### Looks
- **Themes** (Float, Lumière, Metro, Soft Glass… and your own), icon packs, **sound packs**, fonts; backgrounds of
  blurred covers, the album's colors or rotating artist photos; particles, frosted glass, fades and slides throughout.

### Plugins and control
- **Plugins** that add menu actions, or bring a program of their own, installed with a double-click on a `.lyraplugin`.
- **Soulseek** (its own `.lyraplugin`): search the Soulseek network, download albums straight into the new-music
  review, share your library — self-contained, nothing else to install.
- **Media server** (its own `.lyraplugin`): your library on your phone and other computers, at home or away (Tailscale),
  with any Subsonic app (Symfonium, Feishin, DSub…), songs converted for mobile data, and Lyra's music videos and
  Atlas' films and shows for Lyra's own apps.
- **Lyra Remote** (Android, included): browse and play the PC's library, the queue, playlists and lyrics (and edit
  them), download music to the phone, and — with the media server plugin on — watch Atlas' films and shows and the
  music videos on the phone itself (converted on the PC when the phone can't play a file). *Settings › Sharing and control › Get the phone app* gives the address to
  download it from the PC.
- A **control API** for Stream Deck, Game Bar widgets and scripts, the taskbar's song card and buttons, Windows' media
  controls.
- English, Portuguese (Brazil) and Spanish.

## Atlas: features

- **A library of films, TV shows and anime** from your folders, with posters, backdrops, plots, cast and ratings from
  TMDB, OMDb (IMDb ratings), TVmaze, AniList, MyAnimeList, Wikipedia and Fanart.tv — anime and Japanese, Korean and
  Chinese titles found by their own names.
- **Shows by season and episode**, with episode titles; **collections** (film series, in order, or yours) and groups you
  name yourself.
- **A home screen** like a streaming service's: the backdrop of a film, Continue watching, Recently added, Not watched
  yet, Favorites.
- **Plays everything**, DVDs with their menus, Blu-ray folders and ISOs included: audio tracks, subtitles (downloaded
  from OpenSubtitles too), chapters (renamable), resume where you stopped, watched marks.
- **Organizes the files** into folders from their information (`TV shows\Show\Season 01`…), undoable, and keeps each
  video's information beside it, so nothing is lost when files move.
- **Imports from Kodi** (its library, watched marks and resume points).
- **TV mode** for the couch and a **mini player**; the same themes and controls as Lyra.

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

What changed in each version: [CHANGELOG.md](CHANGELOG.md).

## Repository layout

```
app/         Lyra and Atlas (WPF, .NET 8): the TV mode, the desktop mode, the mini player, the engine (app/Core/Local)
plugin/      The MusicBee plugin, for the MusicBee mode (.NET Framework 4.8)
plugins/     Lyra's own plugins, released on their own (.lyraplugin): soulseek/, server/ (the media server)
android/     Lyra Remote, the Android app (built by build.ps1 when Java 17 and the Android SDK are there)
shared/      Video code (shared/Video: video library, information sites, VLC player, folder browser)
installer/   Inno Setup script for the Windows installer
docs/        Documentation (also the GitHub Pages site)
tools/       Helper scripts
build.ps1    Builds the apps, the plugin and the installer
```

Lyra Remote's own `android/README.md` says how to build it by itself and pair it.

## Signing

`build.ps1 -SignThumbprint <thumbprint>` (or `$env:LYRA_SIGN_THUMBPRINT`) signs the apps, the installer and the Soulseek
plugin with an Authenticode certificate from Windows' certificate store (`-TimestampUrl` changes the timestamp server).
Without one, nothing is signed and Windows' SmartScreen warns about the installer.

## License note (video)

The video player uses VLC through LibVLCSharp. DVD playback needs VLC's GPL plugins (libdvdnav, libdvdread), which come
from the `VideoLAN.LibVLC.Windows.GPL` package, so builds that include them must be distributed under the terms of the
GPL.

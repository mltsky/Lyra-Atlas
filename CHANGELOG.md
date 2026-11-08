# Changelog

## 1.0.0

Add-on manager (Settings → Add-ons): install themes, sound packs, icon packs and plugins from .zip / folder / drag-and-drop; use, delete or hide them. **Plugin system** (`plugin.json` manifests adding actions to track / album / artist / Now Playing menus) with a bundled *YouTube music video* plugin; Now Playing options menu (Options button / right-click the cover). See docs/addons.md and docs/writing-plugins.md.

Video fix for YouTube error 153 (the player is now hosted on a virtual https page and driven through the YouTube player API); per-item plugin toggles; optional video button on Now Playing; custom video search text; short menu text option.

In-app video playback for plugins (`video` / `webview` actions, WebView2): the YouTube plugin now plays the music video inside the player.

Mouse support everywhere (hover select, right-click, back button, on-screen Back/Menu button, draggable bars, click-to-seek lyrics, hiding pointer) — see docs/controls.md.

Late additions: sparkle styles **bokeh**, **tiny stars** and **fairy dust** (theme `effects.sparkleStyle`, overridable in Settings → Animation & effects); a **thin line** visualizer shape (open stroke, no fill or base); the visualizer now draws *behind* the cover art and all UI; new themes *Fairy Dust*, *Bokeh Night*, *Starfield* and *Aurora Glow*.

First release. Everything below was developed as the `screens-v1` … `screens-v46` series; the full (Portuguese) history is in
[docs/legacy/app-history.pt-BR.md](docs/legacy/app-history.pt-BR.md) and [docs/legacy/plugin-history.pt-BR.md](docs/legacy/plugin-history.pt-BR.md).

Highlights of the 1.0 feature set:

- Now Playing screen with synced lyrics (sync by hand, edit, re-sync, romanization of Japanese/Korean/Chinese/Cyrillic).
- Library browser (artists, albums, tracks, favorites tab), playlists, playing queue, search, sorting and filters.
- Favorites and ratings for tracks, **albums** and **artists** (half-star ratings), ban, "hold favorite to ban".
- Artist biography panel, artist image gallery (saved locally, with banning), technical file info panel.
- Themes, icon packs, fonts, English / Portuguese / Spanish, controller button guides (keyboard, Xbox, PlayStation).
- Mini player with its own library, queue, settings and on-screen keyboard.
- Tag and cover editing with backups and undo (through the plugin).
- Installer for the app and the MusicBee plugin.
- Queue: choosing a track no longer deletes the earlier ones (they move to the end; setting in Behavior → Queue). Needs the matching plugin build.
- On-screen keyboard: L3 jumps to the start of the text, R3 to the end; holding LB/RB/X repeats.
- Lyrics sync: skip forward and delete a line while syncing. Mode/screen changes no longer re-register the held Back button. The artist gallery fills the whole window at its real aspect ratio.

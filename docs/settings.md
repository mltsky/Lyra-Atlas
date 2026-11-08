# Settings

Open with `F6`. Categories are on the left, their options on the right. **↑↓** pick, **→ / A** enter, **← / B** go back. Rows that open a sub-menu are highlighted (accent colour, bold, indented — switch this off in General). Left/right changes a value; `A` activates a button-like row.

Developer-only rows (version tag, rendering mode, data and log folders, the F9 diagnostics toggle) are hidden until you turn on **Advanced → Show developer options**.

## General
Language (English, Português (Brasil), Español, or automatic), capitalization of interface words, highlight of sub-menus, start screen, window mode (`Alt+Enter`/`F11`), remember window state, minimize to the system tray, show notifications (toasts), hold-favorite-to-ban.
Sub-menu **Splash & goodbye screens**: splash on/off, goodbye screen, titles, background (colour / cover / artist / collage), dimming, colours, preview.

## Add-ons

[Themes, sound packs, icon packs and plugins](addons.md): install from .zip or folder (or drag onto the window), use, switch on/off, delete or hide.

## Appearance
- **Theme and Fonts** — theme (Float, Lumière, Metro Colors, Metro Dark, Soft Glass, plus any you add), icon pack, menu and lyrics fonts, UPPERCASE menus/tabs, highlight colour from the album.
- **Background** — cover blur, colours or rotating **artist photos**; blur strength, dimming, rotation interval, screen dimming behind menus.
- **Lists & selection** — selection highlight style, tab style, edge fade.
- **Animation & effects** — sparkles and their style (sparkle, bokeh, tiny stars, fairy dust), screen transition and duration.
- **Now Playing** — cover corners, rounded bars, rating style, volume bar, smooth volume, open Now Playing when choosing music.
- **Main Menu** — alignment, title, which entries show, hold-Back-for-mini, background.
- **Library** — Artists / Albums / Tracks: view (grid/list) and size, favorites tab, heart colour (theme, album colour or white), album filter, album captions (position, background, alignment, artist, year/type), cover corner radius, pages' backgrounds, remember the open artist/album between tabs.
- **Artists and Bio** — picture shape, bio background opacity, show the bio source.
- **Lyrics** — style, size, alignment, italic/bold current line, colours, offset, sync tools, **Romanization** (where to show it, online lookup, separator, reset edits).
- **Visualizer** — placement, style, colours, opacity, bars, height, show on the main menu.
- **Buttons & hints** — show button guides, controller button style (keyboard / Xbox / PlayStation), colours, size, position.

## Sound
Interface sounds, volume, sound pack (drop your own pack in the sound packs folder), sounds for movement and startup, test, open the folder.

## Behavior & menus
- **Navigation & rating** — Back from Now Playing returns to the library, rating pop-up mode (track / album / both), favorite the album from the pop-up, search while typing.
- **Now Playing shortcuts** — lyrics on by default; R3 favorites the artist in the artist panel; → opens the gallery; ← shows the file info. Each can be turned off.
- **Popup menus** — card opacity and blur, flatten one-item groups, header (item name / kind / off), "options" word, uppercase header, group ratings, scroll long menus and rows before scrolling.
- **On-screen keyboard** — layout, key height, key background, blur, capitalization, fade of the top edge, opacity, dim.
- **Queue, tags & library** — add-to-queue behaviour, what selecting a track plays, confirm before saving tags, reload the library.

## Controls and Guides
Customize controls (rebind anything), controller type (auto / XInput / DirectInput).

## Mini player
Open it, plus all of its options — see [Mini player](mini-player.md).

## MusicBee
Plugin version (with a warning if it is older than the app needs), start MusicBee automatically, startup mode (minimized / hidden / normal), MusicBee location, keep focus here after launch, close MusicBee when exiting.

## Advanced
Show developer options; open the themes folder and the fonts folder; clear the cover and artist cache. With developer options on: version tag, rendering mode (software rendering — needs a restart), open the data folder (settings and `crash.log`), open the plugin log folder.

## Themes, icon packs, languages
Themes (`theme.json`), icon packs and language files are loose files next to the program in `Themes\`, `Icons\` and `Languages\`, so you can copy, edit or add your own without rebuilding. Fonts you add go in `%AppData%\HtpcPlayer\Fonts`.

## Where things are stored
`%AppData%\HtpcPlayer\` — `config.json` (settings), `Covers\`, `Artists\` (photos and bios, cached ~30 days), `Gallery\` (saved artist galleries), album and artist favorites/ratings, banned image list, `bridge.json` (written by the plugin), `crash.log`.

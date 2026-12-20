# Settings

**Search:** the first category, *Search*, finds any setting by a word in its name (or in its category's or submenu's name), and lists each one under where it lives (*Appearance › Lyrics*). The results change the setting right there. The search button at the top right (in every settings style) does the same with the mouse, and its ✕ clears the search; `Ctrl+F`, `F7` or the left stick's click open it too.


Open with `F6`. Categories are on the left, their options on the right. **↑↓** pick, **→ / A** enter, **← / B** go back. Rows that open a sub-menu are highlighted (accent colour, bold, indented — switch this off in General). Left/right changes a value; `A` activates a button-like row.

Developer-only rows (version tag, rendering mode, data and log folders, the F9 diagnostics toggle) are hidden until you turn on **Advanced → Show developer options**.

## General
Language (English, Português (Brasil), Español, or automatic), capital letters, pop-up messages, start screen.
Sub-menu **Window and startup**: window mode (`Alt+Enter`/`F11`), remember the window, start hidden in the tray (no splash screen; also `--tray`, see [command-line.md](command-line.md)), minimize to the tray.
Sub-menu **Opening and closing screens**: splash on/off, goodbye screen, titles, background (colour / cover / artist / collage; Atlas: colour / a blurred collage of the posters / a film's blurred backdrop), dimming, colours, preview.
- **Taskbar preview: song card** — the taskbar button's preview shows the song's cover, title, artist and album.
- **Quick search** — the shortcut for the [quick search](quick-search.md) bar (default Ctrl+Alt+Space), its size, always on top, corners, blur and darkening behind it.


## Add-ons

[Themes, sound packs, icon packs and plugins](addons.md): install from .zip or folder (or drag onto the window), use, switch on/off, delete or hide.

Every setting shows a sentence or two about what it does under the list when you choose it.

## Appearance
- **Show where you are** — in the new settings styles, the title says where you are (Settings › Appearance › Library); off: just "Settings".
- **Search in the list** — *Search* as the first category (off: it shows only while something is searched).
- **Search button** — the settings' search at the top right: *Bar* (shows what is searched), *Icon* or *Off*. Its background follows the library's *Search button background*.
- **Settings style** — how this screen looks: *List* (two columns), *Tiles* (a grid of the categories), *Live preview* (one list and a preview of the look on the right) or *Rail and cards* (icons on the left, rows in cards with their explanations, submenus as tabs).
- **Theme and fonts** — theme (Float, Lumière, Metro Colors, Metro Dark, Soft Glass, plus any you add), icon pack, menu and lyrics fonts, UPPERCASE menus/tabs, highlight colour from the album.
- **Background** — cover blur, colours or rotating **artist photos**; blur strength, dimming, rotation interval, screen dimming behind menus. *Album colors*: its look (**soft glows** of the cover's colors, placed differently for each album, or the plain gradient) and how the colors are picked (the cover's palette, its main color in shades, vivid, or deep).
- **Lists and selection** — selection highlight style, *Selection motion* (Off, Pulse: glows up and down; Wave: the outline's parts brighten one after another; Sweep: a light goes round the outline and the glow turns; it moves the outlines of chosen cards, tiles and covers too), tab style, fade at the edges, blur at the edges (what is cut goes out of focus), color the submenus.
- **Animations** — sparkles and their style (sparkle, bokeh, tiny stars, fairy dust), screen transition and duration.
- **Now Playing** — cover corners, rounded bars, rating style, volume bar, smooth volume, open Now Playing when choosing music.
- **Main Menu** — *Home style* (List, Hub or Top shelf), alignment, title, which entries show, hold-Back-for-mini, background.
- **Library** — **Categories**: the tabs of each category (on/off), *Category highlight* and *Highlight color* (how the chosen category and period are marked), *Search button* and its background (for the mouse), *Names in capitals* (MODERN, CLASSICAL, SOUNDTRACKS and the periods), *Names in their category's color* (off: the lines under names in the theme's colors; the category tabs keep theirs), *LT / RT* (switch category or jump by letter), *Soundtrack pictures* (the art downloaded for games, shows and franchises, or their first album's cover). Artists / Albums / Tracks: view (grid/list) and size (the general setting: each tab can have its own, from its view options), favorites tab, heart colour (theme, album colour or white), album filter, album captions (position, background, alignment, artist, year/type), cover corner radius, pages' backgrounds, remember the open artist/album between tabs.
- **Artists and Bio** — picture shape, bio background opacity, show the bio source.
- **Lyrics** — style, size, alignment, italic/bold current line, colours, offset, sync tools; **Romanized lyrics** in every mode (off, under each line, or only the romanization; its size; *Save the romanization…* as a second file `song.romanized.lrc` — which then shows instead of the automatic one and can be edited by hand — or in place of the lyrics). **Romanization** (where to show it, online lookup, separator, reset edits).
- **Visualizer** — placement, style, colours, opacity, bars, height, show on the main menu.
- **Buttons & hints** — show button guides, make the guide fit the screen, controller button style (keyboard / Xbox / PlayStation), colours, size, position.

## Sound
Interface sounds, volume, sound pack (drop your own pack in the sound packs folder), sounds for movement and startup, test, open the folder.

## Behavior
- **Navigation** — Back from Now Playing returns to the library, rating pop-up mode (track / album / both), favorite the album from the pop-up, search while typing.
- **Now Playing shortcuts** — lyrics on by default; R3 favorites the artist in the artist panel; → opens the gallery; ← shows the file info. Each can be turned off.
- **Menus** — card opacity and blur, flatten one-item groups, header (item name / kind / off), "options" word, uppercase header, group ratings, scroll long menus and rows before scrolling.
- **On-screen keyboard** — layout, key height, key background, blur, capitalization, fade of the top edge, opacity, dim.
- **Queue and tags** — add-to-queue behaviour, what selecting a track plays, confirm before saving tags, reload the library.

## Controls
Buttons and keys (rebind anything), controller type (auto / XInput / DirectInput), hold Favorite to ban. Sub-menu **Mouse**: select on hover, back and menu buttons on screen, hide the pointer when idle.

## Mini player
Open it, plus all of its options in four sub-menus (*Look*, *Now playing*, *Window*, *Behavior*) — see [Mini player](mini-player.md).

## Player and library
**Who plays the music**: the player itself (standalone, the default) or MusicBee. Sub-menus **Your music**, **MusicBee's library** and **Sharing and control** (share what's playing with Windows, the control API and its port, and the **Phone remote**: on or off, *Pair a phone…* with a 6-digit code, *Paired phones* to forget one, and its port — see [Control API › Phone remote](control-api.md#phone-remote)). In the standalone mode: music folders (add, stop scanning), look for new music now, look for new music when the app opens, ReplayGain (off / by song / by album, applies next start); and for MusicBee's library: import / sync now, sync once by opening MusicBee hidden, bring in what is new on startup, how to read MusicBee on startup (its XML export — or MusicBee itself when it is open — / open MusicBee hidden, sync and close it), and where the XML export is. **Backups**: back up now, restore a backup (the library only, or with the settings), automatic backups (off / every day / every week), how many automatic ones are kept, a backup before importing, the pictures too, and the backup folder. See [The standalone player](standalone.md).

## Tags and files
Lyra's tag tools (standalone mode). The top rows are:
- automatic tag cleanup (never / new music / new and edited songs);
- MusicBrainz matching (show me first / apply when sure);
- organizing files (move / copy, keeping the originals);
- organize the whole library;
- open folders in (Windows Explorer / the app's file browser).

The sub-menus are:
- **Categories**: *Folders* (folder categories; new classical music and new soundtracks folders), *In the library* (find soundtracks; find classical music; tabs), *Classical* (works from MusicBrainz; work details; Discogs token), *Soundtracks* (look up soundtracks; download art; download descriptions; keep details in: album folders, this app or song tags;). Each category's root folder and naming pattern are in *File organizing*.
- **Soundtrack sources**: *Order and use* (the sites for games, movies, TV shows, anime and franchises: on or off, and their order), *Game sites* (IGDB, SteamGridDB, RAWG and ScreenScraper keys; the LaunchBox database download), *Movie and show sites* (TMDB, TheTVDB, Fanart.tv and OMDb keys, shared with Atlas).
- **Unwanted tags**: the fields to remove, the classical list, add a field, import an Mp3tag action (.mta), remove ID3v1 tags, reset to defaults.
- **Tag fixes**: year as 4 digits, `_` and `%20` as spaces, Feat/Vs/Dj/Mc, publisher → label, double spaces, track numbers without zeros, release types capitalized.
- **File organizing**: for Modern, Classical and Soundtracks each, the library root folder, naming pattern, pattern preview, field rules (Album → Studio Albums; Game → Games) and organize this category; then, for all, move or copy, delete empty folders, organize after tag edits, organize the whole library.
- **Lyrics download**: automatic lyrics download, notify on automatic downloads, save lyrics as (.lrc, in the file, both), lyrics sources (and their order), prefer synced lyrics, genres to skip, retry missing lyrics after, download lyrics for new music.
- **Romanization and translation**: artist name, keep original album artist, match sort tags, title, album name, save title romanization/translation tags, translation language, translate Latin-script names.
- **MusicBrainz**: matching mode, fields to update, full artist credits, use original release year, full release date, fill missing genres, download covers, replace existing covers, MusicBrainz IDs.
- **New music**: the new music folder, review first or add automatically, review new music, the review's main button (look and color), refused releases, watch for new files, match on MusicBrainz, organize into library, automatic tag cleanup, scan now.

See [Tags and files](tagging.md).

## MusicBee
In the standalone mode only MusicBee's location is used here (to open it for an import). In the MusicBee mode: plugin version (with a warning if it is older than the app needs), start MusicBee automatically, startup mode (minimized / hidden / normal), MusicBee location, keep focus here after launch, close MusicBee when exiting.

## Add-ons
One list: **Install an add-on…** first, then what is installed in sections — Streaming, Plugins (a click opens that add-on's page: on/off, its settings, details, delete), then Theme, Sound pack and Icon pack, each one row that cycles through the installed ones, with a *Manage…* row to delete, hide or restore. The video plugin's settings are in **Videos › Video plugin**.

## Advanced
Developer options (their rows are in the **Developer** sub-menu); open the themes folder and the fonts folder; clear the cover and artist cache. With developer options on: version tag, rendering mode (software rendering — needs a restart), open the data folder (settings and `crash.log`), open the plugin log folder.

## Themes, icon packs, languages
Themes (`theme.json`), icon packs and language files are loose files next to the program in `Themes\`, `Icons\` and `Languages\`, so you can copy, edit or add your own without rebuilding. Fonts you add go in `%AppData%\HtpcPlayer\Fonts`.

## Where things are stored
`%AppData%\HtpcPlayer\` — `config.json` (settings), `LibraryBackups\` (the library backups, unless you chose another folder), `Covers\`, `Artists\` (photos and bios, cached ~30 days), `Gallery\` (saved artist galleries), album and artist favorites/ratings, banned image list, `bridge.json` (written by the plugin), `crash.log`.

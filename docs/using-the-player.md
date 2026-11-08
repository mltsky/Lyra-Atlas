# Using the player

## Screens

| Screen | Open with | What it is |
|---|---|---|
| **Now Playing** | `F1` | Cover, title, progress, volume, rating, lyrics. |
| **Main menu** | `F2` / Start / `Tab` | Now Playing, Library, Playlists, Queue, Search, Settings, Quit. |
| **Library** | `F3` | Artists, Albums, Tracks (and an optional Favorites tab). |
| **Playlists** | `F4` | Your MusicBee playlists. |
| **Playing queue** | `F5` | What plays next. |
| **Settings** | `F6` | See [Settings](settings.md). |
| **Controls** | Settings → Controls and Guides | Rebind every key and button. |

`A` / `Enter` selects, `B` / `Esc` goes back. The button guide at the bottom always shows what the buttons do right now (it adapts to keyboard, Xbox or PlayStation).

## Now Playing

- **↑ ↓** change the volume. **← →** open the side panels (below).
- **Space / A** play/pause, **PageUp/PageDown or LB/RB** previous/next, **Ctrl+←/→ or LT/RT** seek 5 s.
- **L / Y** toggles lyrics. **Hold** it for quick lyrics options (style, size, offset, sync…).
- **F / R3** loves the track. **Hold** it to **ban** the track instead (can be turned off).
- **G / L3** opens the rating pop-up (track, album or both — configurable), with half-star ratings and a heart button.
- **S** shuffle, **R** repeat, **M** mute.

### Left panel: the queue

**←** slides the queue in from the left. Move with ↑↓, `A` plays the selected track, `Y/Delete` removes it, `X/T` opens its options (queue actions, rating, tags…).

Press **←** again to show the **technical info** of the playing file (format, bitrate, sample rate, channels, size, play and skip counts, dates). It opens in its own panel on the left; the queue and the cover slide to the right. Nothing in that panel is selectable — ↑↓ scroll, **→** / `B` closes it.

### Right panel: the artist

**→** slides the artist panel in from the right: photo, biography (↑↓ scroll), and the previous/next tracks. `A` offers jumps to the artist, album or queue in the library.

- **R3 / F** favorites the artist (a ♥ appears beside the name).
- **→** again opens the artist's **image gallery** (below).

### Image gallery

A panel that covers the **whole window**, following the real shape of your screen (not a 16:9 box), with the artist's images. The first time it downloads them and **saves them on your computer**; after that it opens from the saved copy without going online.

- Arrows move, `A` opens the image almost full screen with rounded corners (it fades in and out). **LB/RB** (or ←/→) switch to the previous/next image with a slide.
- `X` / `T` (square on PlayStation) **bans** the image: it disappears from the gallery and is no longer used in the rotating artist background.
- `Y` / `L` (triangle) switches between the allowed images and the **banned** ones, where `X` / `T` allows an image again.

## Library

Tabs: **Artists**, **Albums**, **Tracks** (`LB/RB` switch). Artist → albums → tracks. `A` opens or plays (from the chosen track), `Q` adds to the queue, `N` plays next, `B` goes up one level, `Y` jumps to Now Playing.

- **Select / O — View options:** search, sort (primary and secondary field, ascending/descending), filters (favorite artists, favorite/rated albums), view mode (grid/list) and size.
- **X / T — Item options** for what is selected. Grouped into sub-menus: *Track*, *Queue*, *Favorites & rating*, *Tags*, *Artist*, *Album* (only the groups that apply are shown; a group with one item shows it directly).
- **R3 / F** favorites the selected track, album or artist. **Shift+F** favorites the album of the selected track. **B** bans the track.

Favorites and ratings:
- **Tracks:** stored in MusicBee (the *Love* flag and the track rating, with half stars).
- **Albums and artists:** stored by HTPC Player (`%AppData%\HtpcPlayer`). The album rating shown is your own if you set one; otherwise the average of its track ratings.

## Queue

`A` plays that entry. The earlier entries are **kept** (they move to the end of the queue); turn this off in Settings → Behavior & menus → Queue, tags & library to get the old behavior, where earlier entries are dropped. `Y/Delete` removes. Items can be reordered by grabbing them in the queue options.

## Lyrics sync

When syncing unsynced lyrics (lyrics options → *Sync*): `A` / `Enter` / `Space` marks the line that is being sung, `RB` inserts a blank line, **`R3` / `F` deletes the line that is waiting to be marked** (junk like "[Chorus]"; `B` brings it back), **`RT` / `→` skips 5 s forward**, `LT` / `←` / `X` goes 5 s back, `Y` pauses, `B` undoes, Select finishes. The finish menu also has *Delete the current line* and *Skip forward 5 s*.

## Tags and covers

In the item options → *Tags*: edit title, artist, album, genre, year, track/disc numbers, composer, comment, lyrics and more, for one or many files. The plugin keeps a backup of what it changes and can **undo**. Covers can be searched online (iTunes, Deezer, MusicBrainz) and applied to many files. Optionally the app asks for confirmation before saving tags.

## Lyrics

Lyrics come from MusicBee (embedded/downloaded) and from `.lrc`, `.srt`, `.vtt`, `.txt` files next to the audio. The best candidate is used. Unsynced lyrics can be **synced by hand** while the song plays; synced lyrics can be edited and re-synced. Japanese, Korean, Chinese and Cyrillic text can show a **romanized** line (offline, with an optional online lookup for kanji/hanzi).

## Menus and headers

Pop-up menus remember where you were when you go back from a sub-menu. Menu headers can show the item's name, only the kind (Track / Album / Artist), or nothing; they can be uppercase, and the word "options" can be dropped. Sub-menu rows can be highlighted (accent colour, bold, indented, no arrow) — all in Settings → Behavior & menus.

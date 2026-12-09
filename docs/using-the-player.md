# Using the player

## Screens

| Screen | Open with | What it is |
|---|---|---|
| **Now Playing** | `F1` | Cover, title, progress, volume, rating, lyrics. |
| **Main menu** | `F2` / Start / `Tab` | Now Playing, Library, Playlists, Queue, Search, Settings, Quit. |
| **Library** | `F3` | Artists, Albums, Tracks (and an optional Favorites tab). |
| **Playlists** | `F4` | Your playlists. Options on a playlist: play, rename, delete, new playlist. |
| **Playing queue** | `F5` | What plays next. |
| **Settings** | `F6` | See [Settings](settings.md). |
| **Controls** | Settings → Controls and Guides | Rebind every key and button. |

**Home styles** (*Settings › Appearance › Main Menu › Home style*):

- **List**: the classic menu, with Now Playing's card beside it.
- **Hub**: big tiles (Now Playing with its progress, Library, Search, Videos, Queue, Settings) over shelves of albums: today's picks (the same all day) and your favorites (or the best rated). A on an album plays it; X / Square opens its page in the library, and B / Circle there comes back to the home screen. New music waiting in the review gets a line of its own.
- **Top shelf**: the menu across the top (← → or LB / RB). Under it, what the item holds: Now Playing's big card, the Library's categories (A opens one), or a line about the item. Today's picks are always at the bottom (A plays one, X / Square opens its page).

**Settings styles** (*Settings › Appearance › Settings style*): *List*, *Tiles* (D-pad through a grid of categories), *Live preview* (the look updates as you change it) and *Rail and cards* (LB / RB go through a category's submenus; switches for on/off; each row's explanation under it). All four have the same settings.

`A` / `Enter` selects, `B` / `Esc` goes back. The button guide at the bottom always shows what the buttons do right now (it adapts to keyboard, Xbox or PlayStation).

## Playlists

- **New playlist:** a playlist's options › *New playlist…*, or a track's options › *Playlists* › *New playlist with this track…*.
- **Add a track:** its options › *Playlists* › *Add to…* and the playlist.
- **Remove a track:** inside the playlist, the track's options › *Playlists* › *Remove from this playlist*.
- **Rename or delete:** the playlist's options (deleting asks first: Cancel or Delete it).
- **Not bringing in MusicBee's playlists:** *Settings › Player and library › Bring in MusicBee's playlists* off.

In the MusicBee mode these go through MusicBee; renaming there makes a new playlist with the same tracks and deletes the old one.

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

A panel that covers the **whole window**, following the real shape of your screen (not a 16:9 box), with the artist's images. First come the pictures already kept for the artist (the ones the rotating background shows, and the photo and background you chose), then what TheAudioDB and Deezer have, searched by the artist's name and by its romanized or translated form ("宇多田ヒカル" and "Hikaru Utada"). Deezer's look-alikes with another name are left out. The same picture appears once. The online part is **saved on your computer** for a week, then searched again.

- Arrows move, `A` opens the image almost full screen with rounded corners (it fades in and out). **LB/RB** (or ←/→) switch to the previous/next image with a slide.
- `X` / `T` (square on PlayStation) **bans** the image: it disappears from the gallery and is no longer used in the rotating artist background.
- `Y` / `L` (triangle) switches between the allowed images and the **banned** ones, where `X` / `T` allows an image again.

## Library

Tabs: **Artists**, **Albums**, **Tracks** (`LB/RB` switch). Artist → albums → tracks. `A` opens or plays (from the chosen track), `Q` adds to the queue, `N` plays next, `B` goes up one level, `Y` jumps to Now Playing.

- **Select / O — View options:** search, sort (primary and secondary field, ascending/descending), filters (favorite artists, favorite/rated albums), view (cards, grid, list, names only; works by form and shelves in the categories), size, pictures, and *Reset this tab's view*. Each tab keeps its own, in each category.
- **↑ at the top of the list** reaches the buttons above it (a composer's periods, then the categories); ← → choose, A presses, ↓ or B come back.
- **The mouse** can click the categories, the periods, the tabs and the search bar at the top right.
- **LT / RT** switch category; each category comes back to its own last tab and place.
- **Games, movies, shows and franchises** show their own art: a cover on their tiles and cards, and a wide background behind their page. Their details are kept in each album's folder ([soundtrack files](soundtrack-files.md)).
- **Search lyrics ↔ Search music:** in the search box, the button beside the title (or **RT**, or `Tab`) switches what is searched; the search bar at the top right shows which one (*Music* or *♪ Lyrics*, a click switches it). With lyrics, the songs are found by the words in their own lyrics (when some songs have the words together, "my gun", only those are listed; otherwise the songs with all the words anywhere): the `.lrc` or `.txt` beside the song and the lyrics in its tags, synced or plain. The artists and albums tabs show the ones with such songs, and the line under the tabs shows the chosen song's line with the words. The first time, every song's lyrics are read (it says how far); after that only songs whose file or lyrics changed (kept in `library/lyrics-index.json`). The choice lasts while the app is open (it opens searching music), and the mini player shares it. The settings' search is never in the lyrics. Not in the MusicBee mode.
- **Autofill:** suggestions above the search keyboard's keys (↑ from the top row reaches them, ← → choose, A takes one; or click one). Searching music they are the library's names (artists, albums, songs, composers) and one replaces what is typed; searching lyrics they are the lyrics' words that start like the last word typed, the most used first, and one finishes that word.
- **The search looks in all three categories:** each category shows how many songs it has for it, and an empty one says where the results are.
- **X / T — Item options** for what is selected. Grouped into sub-menus: *Track*, *Queue*, *Favorites & rating*, *Tags*, *Artist*, *Album* (only the groups that apply are shown; a group with one item shows it directly). A menu opened from a group (*Edit details…*, *Change pictures…*, *Find the right game…*, *Category…*, *Look up on VGMdb or Discogs…*) goes back to that group, not to the first list.
- **R3 / F** favorites the selected track, album or artist. **Shift+F** favorites the album of the selected track. **B** bans the track.

Favorites and ratings:
- **Tracks:** stored in MusicBee (the *Love* flag and the track rating, with half stars).
- **Albums and artists:** stored by Lyra (`%AppData%\HtpcPlayer`). The album rating shown is your own if you set one; otherwise the average of its track ratings.

## Queue

`A` plays that entry. The earlier entries are **kept** (they move to the end of the queue); turn this off in Settings → Behavior & menus → Queue, tags & library to get the old behavior, where earlier entries are dropped. `Y/Delete` removes. Items can be reordered by grabbing them in the queue options.

## Lyrics sync

When syncing unsynced lyrics (lyrics options → *Sync*): `A` / `Enter` / `Space` marks the line that is being sung, `RB` inserts a blank line, **`R3` / `F` deletes the line that is waiting to be marked** (junk like "[Chorus]"; `B` brings it back), **`RT` / `→` skips 5 s forward**, `LT` / `←` / `X` goes 5 s back, `Y` pauses, `B` undoes, Select finishes. The finish menu also has *Delete the current line* and *Skip forward 5 s*.

## Tags and covers

In the item options → *Tags*: edit title, artist, album, genre, year, track/disc numbers, composer, comment, lyrics and more, for one or many files. The plugin keeps a backup of what it changes and can **undo**. Covers can be searched online (iTunes, Deezer, MusicBrainz) and applied to many files. Optionally the app asks for confirmation before saving tags.

## Lyrics

Lyrics come from MusicBee (embedded/downloaded) and from `.lrc`, `.srt`, `.vtt`, `.txt` files next to the audio. The best candidate is used. Unsynced lyrics can be **synced by hand** while the song plays; synced lyrics can be edited and re-synced. Saving asks where: a `.lrc` file, in the song file, or both. Old embedded synced lyrics (`SYLT`) are removed so the new timings show; the previous `.lrc` is kept as `.lrc.bak`. In the editor's menu, **Shift all lines** moves every line's time with ← → (0.1 s at a time, later or earlier) or by an exact number of seconds (A), and **Shift this line and the next ones** does the same from the chosen line on. In Lyra, the lyrics options (hold the lyrics button) also offer **Find lyrics…** for the playing song and **Share its lyrics on LRCLIB…** (see [Tags and files](tagging.md#lyrics-download)). Japanese, Korean, Chinese and Cyrillic text can show a **romanized** line (offline, with an optional online lookup for kanji/hanzi).

## Menus and headers

Pop-up menus remember where you were when you go back from a sub-menu. Menu headers can show the item's name, only the kind (Track / Album / Artist), or nothing; they can be uppercase, and the word "options" can be dropped. Sub-menu rows can be highlighted (accent colour, bold, indented, no arrow) — all in Settings → Behavior & menus.

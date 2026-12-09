# Desktop mode

A normal window made for the mouse, in the style of foobar2000's Eole theme. It is the third way to use the app, next to the **TV mode** (the full-screen player) and the **mini player**.

## Opening it

- `F12` in the TV window or the mini player. `F12` in the desktop window goes back to the TV mode.
- The tray icon's menu: *Open desktop mode*.
- The mini player's menu: *Desktop mode*.
- The command line: `--desktop` (or `--toggle-desktop`). See [command-line.md](command-line.md).
- If the app was closed while in desktop mode, it opens in it next time (see *Open at startup* in the settings). A click on the tray icon also opens the mode used last.

Opening the desktop window hides the TV window and the mini player. The buttons at the top right switch to the mini player or to the TV mode. When you close a mini player that was opened from the desktop window, the desktop window comes back.

## The window

- **Top bar:** the categories (Modern, Classical, Soundtracks), the search box, the look button, the mini player and TV mode buttons, and the window's own buttons. Drag the bar to move the window, double-click it to maximize, and drag the edges to resize. The size, place and maximized state are remembered.
- **Filter column** (left): the category's artists (composers in Classical, franchises in Soundtracks; titles marked *Not part of a franchise* are left out), with their pictures. The **+** adds tabs listing any tag (genre, year, decade, the composers' period, the game or series...); right-click a tab to remove it. Each category keeps its own tabs. Click one to see only its albums, and right-click it to play or queue all of them. Drag the line beside the column to make it wider or narrower.
- **Albums:** a wall of covers.
  - Click a cover to open the album right under its row: its cover, its title, "artist · year" (and its type, when asked), and its songs, in two columns when there are more than six. Click the cover again to close it.
  - Double-click a cover to play the album (or the other way round: see *A click on a cover* in the settings).
  - Right-click a cover for *Play*, *Shuffle*, *Play next* and *Add to queue*.
  - In the songs: double-click a song to play the album from it. Right-click a song for *Play from here*, *Play next*, *Add to queue* and *Love*.
  - The album playing has its title in the accent, and so does the song playing.
  - The opened album's card spans the library's width and takes the cover's colors in a pattern, blending from the last album opened; the arrow above it takes them too. A reflection of the cover fades out below it when there's room, and the song playing shows the line being sung under it. Its rating shows at the right under the mouse (click a star to rate it), and so do each song's heart and stars.
- **Sorting:** the button at the top right of the albums sorts them by artist, title, year, type or number of songs, in either order. In Classical, *Albums / Works* switches between the recordings and the works.
- **Search:** the search button at the top right opens a field. It searches the albums by their title, artist and year, and by their songs' titles and artists. `Ctrl+F` goes to the search box and `Esc` empties it.
- **Genres:** *Tools › Clean up genres…* joins genres spelled in different ways into one (see [Tags and files](tagging.md#cleaning-up-genres)).
- **Lyrics search:** the note button inside the search field switches to searching the songs' lyrics (only with the app's own library, not with MusicBee). The first search reads every song's lyrics, which takes a moment. The albums with matching songs are shown; an opened album shows the line found under each matching song (the song playing too).
- **Playback bar** (bottom), in the cover's colors:
  - Left: the cover (click it to open its album in the wall), then previous, play/pause, next, stop, shuffle and repeat.
  - Middle: the song (title · artist) above the position bar. Click or drag the bar to seek.
  - Right: love, and the volume button. Its bar slides out under the mouse; a click mutes, and the mouse wheel changes the volume.

## Albums' videos

An opened album lists its videos after its songs, numbered from their files' names; a double click plays one (full screen; when it ends or is closed, the desktop mode comes back). A video belongs to an album when it is in the album's folder, when the video library links it to the album's songs, or when the video library has it under the album's artist in a folder named after the album.

A video counts as an album's when it's in the album's folder, linked to its songs, or in a folder named after the album inside one named after its artist (…\Artist\Album). Discs (DVD, Blu-ray, images) are releases of their own and never count. *Organize the files* (the video library) leaves a video in place when its folder has music files: an album's videos stay with it. Tools › *Move N album videos into their albums' folders* brings back the ones it moved before (with a backup to undo); the music folders are then added to the video library as music-video folders.

## Videos

The **Videos** tab (Ctrl+3) is the video library (the same one as the TV mode's Videos page):
- Its kinds as tabs (only those with videos): music videos, live shows, DVDs, films, shows. The top bar's search (🔍, or the search key) finds videos while this tab is shown.
- The posters, newest first: a film upright, a music video or live show wide; a show is one poster that opens its episodes; a set (videos joined in the TV mode, like the two discs of one DVD) is one poster that opens its videos; a video half watched has a mark under it.
- **By artist** (the button at the right of the kinds, or Settings › Window › Videos): music videos, live shows and music DVDs as one poster per artist, its videos inside; films and shows stay as they are.
- A click plays it right in the tab, the picture filling it, its controls over it at the bottom: back to the videos (it keeps playing, and comes back when you return to the tab), the time, −10 s, play/pause, +10 s, stop, full screen. The controls, the title at the top and the pointer fade away while it plays and the mouse rests. `Space` pauses, `←` `→` move 10 seconds, `F` / `F11` or a double click is full screen (over the whole screen, still in the desktop mode), `Esc` leaves the full screen, then goes back to the videos.
- A DVD's menu: the arrows and `Enter` choose in it, or the pad at the right of the picture (with *Title menu*); a click on the picture is Enter.
- The playback bar at the bottom shows the video while it plays (its title, its poster, its position; its buttons pause it, move it 10 seconds, stop it); when it closes, the bar is the song's again. Settings › Window › Videos › *Hide the playback bar in Videos* takes the bar away in this tab.
- A video pauses the music (play goes on from where it was).
- While a video plays, the playback bar has its buttons: its chapters (when it has some), −10 s, play, +10 s, stop, full screen. The controls over the picture (with the position bar) come at full screen, or when the bar is hidden.
- A DVD's menu takes the mouse: click its buttons (the arrows and `Enter` work too).
- A video stopped halfway asks: continue, or from the start (Settings › Window › Videos › *A video watched halfway*).
- The video's poster gives the window its colors, as a song's cover does. **Theater** (the button by *By artist*, or Settings › Window › Videos › *Theater mode*): the window goes black around a video playing.
- Now Playing shows the video: its title, its artist or show, its poster (in its own shape), its artist's biography and pictures.
- The player's menu (⚙, or `O`) opens small at the bottom right, in the window's look.
- The TV mode button while watching a video takes the video to the TV mode, full screen; the desktop mode button during a video in the TV mode brings it to the Videos tab.

## Syncing and editing lyrics

Now Playing's lyrics tab has a **⋯** button (or right-click the lyrics) with the TV mode's lyrics tools, in a card of their own:
- **Sync these lyrics** (lyrics without times; or *Paste lyrics and sync them* when the song has none: paste them first). *Start* plays the song from the beginning; press `Space` (or `Enter`, or *Mark*) as each line starts being sung. `B` adds a blank line at the current time, `⌫` undoes, `←` `→` move 5 s, `Delete` drops the line waiting, `P` pauses, *Start over* begins again.
- **Re-sync these lyrics** (synced ones): the same, over their lines.
- **Edit these synced lyrics:** click a line (or `↑` `↓`); `←` `→` move its time 0.1 s (`Shift`: 1 s), `Enter` plays from just before it, `M` sets it to now, `F2` or a double click edits its text, `Insert` adds a line, `Delete` removes it; shift every line (or this one and the next ones) by an amount.
- **Save** (`Ctrl+S`): as a .lrc beside the song, in the song's tag, or both (the app's own player; the choice is kept), or a .lrc with MusicBee. Closing with changes not saved asks first. If the song changes, marking stops (what's done can still be saved).

## Booklets

An album with a booklet shows *Booklet* under its title (and in its menu). A booklet is the album's booklet folder — "Booklet", "Scans", "Encarte", "Livret", "Artwork" or "Inlay" inside the album's folder — with its pictures in their natural order (2 before 10), plus the PDFs in the album's folder or there (each page a page).

The viewer covers the window: one page at a time, fitting the window. ← → (or Page Up/Down, the wheel, a click on either side) turn the pages; a double click or `Z` fits the width to read closely (the wheel then scrolls, then turns the page); `T` shows a strip of all the pages; `Esc` closes. The TV mode has the same viewer, in the album's options in the library (left/right, up/down, Accept for the strip, Back).

The album's other pictures (*Other pictures of the album*) leave out the booklet's folder, hidden and system files, pictures under 300 pixels, and repeats.

## Equalizer

The equalizer button in the playback bar (beside repeat) opens it, and lights up when it's on.
- The preamp and 10 bands, 60 Hz to 16 kHz: drag a slider, use the mouse wheel (half a dB a notch), or double-click it for 0.
- **Presets:** 13 built in (Flat, Bass boost, Rock, Classical, Vocals...), and your own: *Save as preset…* keeps the sliders under a name; *Delete this preset* removes one of yours.
- **A preset per album:** *This album* gives the album playing its own preset. With *Switch presets by album* on, an album's preset comes on by itself when it starts; *Albums without one* chooses a preset for the others, or keeps the current one.
- It works with the app's own player. With MusicBee, the switch turns MusicBee's own equalizer on and off (its bands are set in MusicBee).

## Editing tags

Right-click an album for *Edit the album's tags*, or a song in an opened album for *Edit tags* (Ctrl+click and Shift+click choose several songs: their menu edits them together) (the tools button ⚒ has *Edit the song playing's tags* too). The editor is a card over the window:
- A song: all its tags, read from the file (format and bitrate at the top). An album: the fields its songs share; *various* shows where they differ, and typing gives them all the same value.
- Changed fields are underlined in the accent. **Save** (or `Ctrl+S`) writes them, with a backup.
- **Find a cover:** the covers found show in a row under the fields, the one the songs have now first. Click one to apply it.
- **Undo the last change** restores the last backup. **Revert** puts the fields back as they were.
- `Esc`, the ✕ or a click outside closes it, asking first when there are unsaved changes.

## Tools

The tools button (⚒) in the top bar: the song playing's music video and YouTube's TV app (both open in the TV window, and the desktop comes back when they close; a song's right-click menu has *Watch the music video* too), edit the song playing's tags, and with the app's own library (not MusicBee): *Look for new music* (`F5`; scans the library's folders and shows the new albums as they come), *Check the new-music folder*, and *Review new music* with how many releases are waiting.

**Review of new music:** a large card. At the left, the releases waiting (with *Add the ready ones* and *Scan now*); at the right, the one chosen: its cover now and the new one, its match (MusicBrainz, VGMdb or Discogs), the actions (*Add to the library*, *Ready*, *Later*, *MusicBrainz release ▾* to search a source or remove the match, *Cover ▾*, the category, *Refuse*), its album details and its songs as text boxes: a change is sent when the box is left or with Enter, and changed values show in the accent.

## Now playing

The second view (the tabs at the top left, or `Ctrl+2`):
- The cover large at the left, with the song's title, artist and "album · year" under it (only the year, never the full date). Click the cover for the artist's photo.
- Two tabs below:
  - **Lyrics:** the synced lyrics, gliding to each line, with the one sung in the accent (or white, and glowing, when asked) and the others fainter.
  - **Biography:** the artist's photo, name and biography (from the same sources as the TV mode's).
- Click the artist to see their albums in the library, or the album to open it there.

## The side panel: queue and playlists

The panel at the right (the queue button in the top bar, or `Ctrl+Q`) has two tabs.

**Queue:**
- The song playing is marked, and kept in view when it changes.
- Double-click a song to play it.
- Right-click a song for *Play now*, *Play next* and *Remove from the queue*.
- Drag a song up or down to move it. Near the top or bottom edge, the list scrolls by itself.
- Drag the line at its left to make it wider or narrower.

**Playlists:**
- The player's playlists. Right-click one to play it.
- Click one to see its songs, with buttons to play it, shuffle it and go back.
- Double-click a song to play the playlist from it. Right-click a song for *Play from here*, *Play next* and *Add to queue*.
- Changes made in the player show up here.

## Settings

The sliders button in the top bar opens the desktop mode's settings, on a frosted card with tabs at the left. A change applies at once. `Esc` or a click outside closes them.

| Tab | Settings |
|---|---|
| Look | The base look (app, dark, light), *Blurred cover behind*, *Cover colors*, *Corners* (square, soft, round), *Particles*, *Playback bar in the cover's colors*, *Lines between the panels*, tabs in capitals, the card behind the chosen view, *Glow* |
| Library | Cover size, album spacing, *High-resolution covers*, *Typing letters jumps to* (an artist, an album), a click on a cover, the year and type under the covers, the mark on the album playing |
| An opened album | Its cover (left, right), its type after the year, the dot after the number, *Cover reflection*, *Lyrics under the song playing*, romanized or translated names |
| Filter column | Pictures, their shape and size, album counts |
| Now playing | Lyrics size, *Only three lines*, italic, the line sung in white, glowing |
| Visualizer | The spectrum (off, at the foot, behind everything), its shape and colors; sliders for its opacity, height, number of bars, sensitivity and fall speed; peak marks |
| Sound | The output (VLC's, or the app's own: WASAPI shared / exclusive, ASIO, DirectSound, WaveOut), device, bits, sample rate, resampling, buffer, songs in memory, channels and upmix, cross-fade, ReplayGain, logarithmic volume (see [the standalone player](standalone.md#sound)) |
| Side panel | With the library, with Now playing |
| Window | Open at startup, *No splash screen*, *Small splash*, *In the mini player's menu*, the close button |
| Keys | The shortcuts for the search, switching the search between music and lyrics, and the modes (desktop, TV, mini player); the same as the TV mode's Settings › Controls |

## Looks

The look is a base mixed with the song's cover, as you like:

- **Base:** the app's theme (its colors and fonts), plain dark, or plain light.
- **Blurred cover behind:** the song's cover, blurred, behind everything, under a shade in the base's tone.
- **Cover colors:** the cover's colors as a soft gradient over the base.

Mixed, the panels become see-through so the mix shows. When the song changes, the new cover and colors fade in slowly. The look button (◐) has the bases and both mixes.

The accent is always the theme's. In the light look it is darkened if needed so it stays readable.

**Particles:** the theme's sparkles, bokeh, stars or dust float behind everything, as in the TV mode (when the theme has them and *Particles* is on in the main settings too).

**Visualizer:** the music's spectrum, along the foot of the window or behind everything. It uses the same sound capture as the TV mode's visualizer (with the app's own sound output, that output's sound).

**Taskbar:** hovering the app's taskbar button shows the song's card (cover, title, artist, album) with previous, play / pause and next under it (both modes' windows; *Settings › General › Taskbar preview: song card*, off for the window's own picture).

## Keys

| Key | Action |
|---|---|
| `Space` | Play / pause (when not typing) |
| `Ctrl+→` / `Ctrl+←` | Next / previous song |
| `Ctrl+↑` / `Ctrl+↓` | Volume up / down |
| `Ctrl+F` | Search (customizable) |
| `Ctrl+L` | In the search: music ↔ lyrics (customizable) |
| Letters | Jump to the artist starting with them |
| `Esc` | Empty the search |
| `Ctrl+1` / `Ctrl+2` | Library / Now playing |
| `Ctrl+Q` | Show or hide the queue |
| `F12` | TV mode (customizable) |
| `F10` | Mini player (customizable) |

## Closing

The close button (and `Alt+F4`) does what *The close button* setting says. By default it behaves like the TV window's: it ends the app, or goes to the tray when *Minimize to the tray* is on.

## Playlists, bans and keys in the albums

- **Playlists** (the side panel's Playlists tab): **+** makes one, right-click one to rename or delete it. Inside a
  playlist, drag a song to move it, or right-click it for *Move up / to the top / down / to the end* and *Remove*
  (`Delete` and `Alt+↑` `Alt+↓` too). A playlist slides in from the right, and going back slides the list in from the
  left. Any song's or album's menu has *Add to playlist*.
- **Bans:** a song's menu has *Ban (always skip it)*. The player skips banned songs when it moves on (in order or
  shuffled). In the open album a stop sign stands in the heart's place (click it to lift the ban); in the side panel the
  song is faint, with ⊘ before it.
- **Keys in an open album:** clicking an album (or opening it with `Enter`) lets the arrows walk its songs; `Enter` plays
  one, `↑` past the first song or `Esc` closes the album and goes back to the covers. Letters still jump to an artist.
- **Covers:** double-click the open album's cover to see it large (always at one size, whatever its own); `Esc` or a
  click closes it.

## Genres and artists in the left panel

- A genre tag with several genres (`Shoegaze, Dream Pop; Noise`, separated by commas or semicolons; a slash belongs to the name, as in `Singer/Songwriter`): the first is
  the album's main genre, the others its **secondary genres**, shown smaller under it in the open album (*Settings ›
  An opened album*). The left panel lists every genre, or only the first (*Settings › Library › Only the first genre*).
- **Bubbles:** resting the mouse on a genre shows its description (from Wikipedia, in your language when there is one;
  right-click to write your own or search again), and on an artist the start of their biography. Each can be turned off
  in *Settings › Library*.
- **Side panels on hover** (*Settings › Side panel*): the left panel and the side panel hide when the mouse leaves them and
  come back at the window's edge, after the time you choose.
- The left panel's tabs: a line under the chosen one glides to the next one, and the list slides in from its side.

## Finding a setting

The box under *Settings* searches every tab (and every section of *More*) for settings whose name, help or choices have
the words typed. `Esc` empties it first; choosing a tab clears it. *More* lists the TV mode's sections as submenus: click
one to open it, `‹` goes back.

## Artist pictures

Now Playing › Biography shows the artist's pictures under the text (the same gallery as the TV mode's): a click shows one large (`←` `→` the others, `Esc` closes); its buttons, or a right click on a small one, make it the artist's photo or the artist's background, or ban it (it no longer shows for that artist, anywhere).

## What's new

The first start after an update shows what changed since the version you used before, in a card over the window (the wheel or ↑ ↓ scroll, Esc closes). Settings › Window › Updates opens it any time and has *Show what's new after an update*. The TV mode has the same card (Settings › Advanced › *What's new*).

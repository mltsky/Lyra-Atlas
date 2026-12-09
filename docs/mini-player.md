# Mini player

A small always-available window with its own pages: **Now Playing**, **Library** (artists/albums/tracks), **Queue**, **Settings** and a **menu**. Open it with `F10`, the tray icon, *Hold Back in the main menu*, or a **global shortcut** you choose in Settings → Mini player (works even when the app is not focused).

## Atlas's mini player

Atlas has its own mini player, a 16:9 card in the look of its home screen. Its main page is **Now watching**: the video playing (with its progress), or the one you were watching, then three buttons:

- *Now watching*: plays the video in the floating mini window, which takes the video's shape.
- *Library*: tabs for films, TV shows, anime and other videos (▲ ▼ or LB / RB), a row of posters (◀ ▶). A show opens on its seasons (when *Show the seasons* asks, as in the main library), a season on its episodes (the next one to watch is chosen); A plays a video right in the mini window; B goes back.

*Settings › Mini player › Episodes in their own shape*: inside a show or a season, episodes are wide pictures (the episode's own still, or the show's backdrop), three to a row, like the library's list of episodes. Off: posters like the films.

*Settings › Mini player › Open on the video playing*: with a video playing, the mini mode opens straight on it (the floating video) instead of Now watching.
- *Settings*.
- *Exit*.

Hold Back (B) to go back to the full screen; a short press does not close the window. Lyra and Atlas keep separate window places: Atlas starts at the bottom left, Lyra at the bottom right.

The pin and close buttons at the top work in both apps.

## Library in the mini player

Same logic as the main library, with the same two menus:

- **Search lyrics ↔ Search music:** in the search box, the button beside the title (RT or `Tab`) switches it, as in the main library (the same choice). The keyboard's autofill is there too. The search line says *Search the lyrics…* when it looks in the lyrics.
- **Select** (Back button on the gamepad, `O`) — *view options*: search, sort by / then by, ascending/descending, and the artist/album filters.
- **X / T** — *item options* for the selected track, album or artist (play, queue, favorites and rating, tags).
- **R3 / F** — favorites the selected track, album or artist. Hold it to ban a selected track.
- **LB/RB** switch between the tabs: Album artists · Albums · Tracks in Modern, Composers · Albums · Works in Classical (the works open with their movements and recordings), Franchises · Albums · Tracks in Soundtracks. Above them are the library's categories (Modern · Classical · Soundtracks, when there is more than one), the one shown in its own color: click one, or use **LT/RT** (unless *Library triggers* is set to jump through letters; then LT/RT scroll faster, as before). It is the same library as the main player's, so the main library opens on the category chosen here. **Y** returns to Now Playing.

## Window

- **Lyrics page:** *Menu › Lyrics* shows the lyrics on a page of their own: the song at the top, the lines large, the one sung in the accent and in the middle, the others fading with distance and at the edges.
- **Franchises' pictures:** the Franchises tab shows each franchise's own picture (`franchise-…` or `soundtrack-…` beside its songs) when it has one, else its first album's cover.

Settings → Mini player has tabs for **Look** (background, darkness, blur, size, animations), **Menus and keyboard**, **Now playing** (volume, up-next card, rating), **Lyrics** (their place, romanization, size), **Window** (always on top, position, reset position) and **Behavior** (hide the main player while in mini mode, return to the main player on close, global shortcut…). The on-screen keyboard can touch the sides of the window instead of sitting inside a frame.

## The window: size, place, desktops

*Settings › Mini player › Window*:

- **Grows and shrinks from:** the point of the card that stays where it is when its size changes (bottom right by default; any corner, side, or the center). It also applies when the floating video changes shape and to `--mini-size`.
- **Place and size:** *Exact* (screen units) or *Relative to the screen*, which keeps the same place and proportion when the resolution changes (it remembers the screen's height when it was turned on).
- **On every desktop:** the mini player follows to the virtual desktop being shown (Win+Tab).
- **Resize by the edges:** drag an edge or a corner. The card keeps its shape, and the opposite side stays put.
- **Ctrl + / Ctrl − change the size** (Ctrl 0: normal size).
- **Thin border:** the light line around the card (off by default).

From the command line: `--mini-here` brings it to the desktop being shown, `--mini-size=120%` sets its size. See [command-line.md](command-line.md).

## Lyra: videos in the mini player

*Videos* in the mini player's menu (when the video library has any): tabs for music videos, concerts (*Live*), DVDs and other videos, a row of pictures (wide for music videos and concerts). A plays one in the mini player, as the floating video. *Settings › Mini player › Look › The song at the top of the menu* hides the playing song above the menu.

**The floating video's own size:** *Settings › Mini player › Look › Floating video size* sets how big the mini player is while it's a floating video, apart from the card's size (*Window size*). Ctrl + / −, Ctrl 0 and dragging the edges change the size of what is shown: resizing the video leaves the card as it was, and the other way round.

## Now Playing: lyrics, options, equalizer, music videos

- **A click on the cover** (or on the lyrics) moves the lyrics to their next place: the lines under the volume → in the
  cover's place → over the cover.
- **Options** (`O` / Select, or a right click on the cover): the **equalizer** (on/off, the preset, by album, the preamp
  and the 10 bands: `←` `→` change one, A puts it back at 0), the song's **music video**, and its rating.
- **Music videos:** *Watch the music video* (in the options, or a song's menu in the library or the queue) plays it in
  the mini player itself, which becomes the floating video. Opening the mini player while a music video plays takes it
  there too; the full-screen button (or Y) brings it back to the big window.
- **Romanized lyrics** (Japanese, Korean, Chinese, Russian…): each line's romanization under it, or only the
  romanization — *Settings › Mini player › Lyrics*, the same setting as the other modes'.

The settings are in six tabs: Look, Menus and keyboard, Now playing, Lyrics, Window, Behavior.

## Tray

With *Minimize to the system tray* on (Settings → General), the app hides to a tray icon instead of the taskbar; use the tray icon to bring it back.

## Particles and colors

- **Particles** (mini player settings › Window): the theme's sparkles, bokeh, stars or dust (as *Appearance › Effects* sets them) inside the card too, fewer and smaller. They rest while the card is hidden or shows only a video.
- **Names in their category's color** (mini player settings › Look, the same setting as the main window's): off, the categories above the library's tabs use the theme's text and accent instead of each category's color.

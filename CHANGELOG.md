# Changelog

## 2.70.0

- Floating lyrics: new "Always on top" switch (Settings > Lyrics); on by default, off lets other windows cover them.
- Wave progress bar, Line style: much smaller (8, 12 or 16 px by the height setting), and both ends stay pinned on the baseline.
- Wave progress bar: faster. The columns' mapping is worked out once, no allocations per frame, pens and geometry are reused, and it stops redrawing while the sound is silent.

## 2.69.0

- Desktop: the booklet's buttons (width, pages, close) answer clicks again (the window's title bar was taking them).
- Floating lyrics: they open back on a screen when the saved spot is off every screen, show a faint note between lines (so they can be found and dragged), and log where they opened.
- Wave progress bar: new "Line" style, a single thin line rising with the sound (Settings > Visualizer).
- build.ps1: an old Java on the PATH (Java 8) is passed over for Android Studio's JDK, so the Android app builds.

## 2.68.0

- Desktop: an optional wave progress bar (Settings › Visualizer › Wave progress bar): the position bar moves as waves with the live sound, the part played in the accent color and the rest faint. Style (wave or bars) and height (low, medium, high) can be chosen.
- ListenBrainz icon: now the real mark's hexagon as a plain transparent outline, the size of the Last.fm icon.
- Fixed the build error in the TV settings' ListenBrainz row.

## 2.67.0

- ListenBrainz: scrobbling and "now playing" like Last.fm, signed in with your user token (listenbrainz.org/settings) through a small glass card, a top-bar button, and Settings › Listening (also in TV settings). Listens wait offline and go later; it uses the same artist choice as Last.fm.
- Settings › Listening › Top bar icons: switches to hide the Discord, Last.fm and ListenBrainz icons (their settings keep working).
- The ListenBrainz icon is a placeholder until the real picture is added (Assets/listenbrainz.png).

## 2.66.0

- TV mode: the version pill also shows in compact rows (it was hidden there), a little smaller.
- TV mode: in compact rows the faint note after a title ((Remix), (A Cappella)...) sits right after the name, before the artist.

## 2.65.0

- The Last.fm sign-in card takes typing: letters typed in it no longer jump to an album in the library behind it.

## 2.64.0

- Turning on Last.fm scrobbling (the top-bar button or Settings › Listening) without a login opens a small frosted-glass card: user name, password with a *Show password* switch, and *Sign in* (with the API key and secret too when the app has none of its own). Scrobbling turns on once you are signed in; the password is never kept.

## 2.63.0

- TV mode: a song's version (remix, live, instrumental…) is a pill with an outline at the far right of its row, before the heart and the length; what the title says after the name — (Remix), (A Cappella), - Live Session — is small and faint after it, as in the desktop mode.
- Last.fm: the app can bring its own API key (`app/Core/Listening/LastFmApp.cs`: register one at last.fm/api/account/create and put the key and secret there before building). With it, people only sign in with their user name and password and the key and secret rows are hidden; empty, everyone uses their own key, as before.

## 2.62.0

- Add-ons wouldn't install ("needs Lyra 2.61.0"): `build.ps1` built with its own old default version (2.38.0) whatever the project said. It now uses the version in `app/HtpcPlayer.csproj` unless `-Version` is given.
- `build.ps1` packs the YouTube Music and Spotify plugins too, and keeps logs: `build-plugins.log` (all the plugins) and `build-android.log` (Lyra Remote; also says why it was skipped).
- The streaming buttons show up in the desktop mode right after the plugin is installed or switched on (no restart).
- Streaming buttons use a picture of the plugin (`icon.png` in its folder: replace it to change the button); a sign-in pop-up (Google, Facebook, Apple) now opens as a real pop-up, which Spotify's "Continue with" needs; the tab logs its pages to the trace.
- Last.fm settings: *Artist sent* (song artist, album artist, or both fields — the default, as before) and *Composer as artist (classical)* for songs in a folder set as Classical (no composer: sent as usual). They apply to the scrobbles, "now playing" and loves.
- Add-ons: every plugin (YouTube Music, Spotify, Soulseek, Media Server, YouTube Music Videos) is in one *Plugins* list, with each name capitalized. The Discord and Last.fm icons are no longer cut off at the edge.
- The Discord, Last.fm, YouTube Music and Spotify buttons use their logos (outlines, drawn small like the other icons, in the theme's colors; lit when on or open).
- Add-ons page: Theme, Sound pack and Icon pack are one row each that cycles through the installed ones, with a *Manage…* row for delete, hide and restore.

## 2.61.0

- Streaming plugins: YouTube Music and Spotify are separate installable `.lyraplugin` files (`plugins/ytmusic`, `plugins/spotify`; a manifest with a `stream` section and a page script). Each adds a button beside the settings that opens its web player as a tab of the desktop mode, signed in as you. What plays shows in the bar, Now playing, the mini player, the TV mode, Windows' media controls, the control API, Discord and Last.fm (and the listening stats); the app's play, pause, next, previous, seek, volume and mute work the page.
- The Add-ons page is one list: *Install an add-on…* first, then Streaming, Plugins, Themes, Sound packs and Icon packs, each with its status; it refreshes by itself after an install. Removed *Reload plugins*, *Install from a folder*, *Open the add-ons folder* and the per-plugin settings list (a plugin's settings are on its own page). The video plugin's settings moved to Videos › Video plugin. A streaming plugin's page has *Sign out of this service*. A skipped install now says which Lyra version it needs.
- Delete in the library page opens the remove menu for the chosen songs, albums, or the album under the cursor.

## 2.60.0

- Deleting an album now sends its own folder to the Recycle Bin (or just the songs' files when the folder holds other music), so Windows restores it exactly where it was; no more hidden holding folder.
- "Remove from library" is a side panel on the menu, like the others.
- A note after a title — (A Cappella), (Remix), - Live Session... — is shown small and faint even with "Detect editions" off.

## 2.59.0

- Deleted albums go to the Recycle Bin at once (restore them from there).
- Notes after a song's title are recognized more widely — (A Cappella), (Eng. ver.), - Live Session, - 2011 Remaster, Acoustic, Demo, Radio Edit... — and shown small and faint; the ones that name a kind of version fill the Version type.
- The album title's romanization (and the edition) take the card's own color: no more white on white.
- Convert audio: the side panel waits longer before closing, so its buttons can be reached.
- Top bar: Discord and Last.fm switches, and YouTube Music and Spotify buttons (two small plugins that open their web players in the browser).
- New feature guide in docs/ (features, library, tools, listening, sound); README updated.

## 2.58.0

- Toasts: a frosted glass card at the top right, like the menus.
- Convert audio: the side panel stays open when you click in it (formats and kbps choices stay in place).
- Listening stats: top artists show the album artist with its small romanization.
- Artist info: the songs in the credits play on a click (right-click: play, play next, add to queue).
- Tag editor: a Language drop-down; language and version changes show at once, and a song with a version type shows its chip.
- Disc pictures: choosing a disc's picture no longer gets undone when the card's colors change.
- The changelog at the start scrolls with the wheel; the library page no longer fades at its top and bottom.

## 2.57.0

- Tools menu: a Changelog button, and every item can have its own shortcut (Settings › Keys; blank until you set one).
- Convert audio: a side panel like the other menus (format, quality, replace or save in a folder), and lossless ALAC (M4A).
- The song-version chip (Live, Remix...) keeps its own place at the right of the title when the title is long.
- Listening stats: top albums show the album artist with its small romanization.
- Artist info: credits no longer show a count.
- The changelog window scrolls with the mouse wheel.
- Fixed: the tag editor showed nothing (the language fill ran before the form existed).
- Disc pictures: the chip now reacts on press, and trace.log notes the chips and the choice.

## 2.56.0

- New: **Convert audio** (album menu, song menu, Tools): MP3, AAC, Ogg Vorbis, Opus, FLAC or WAV, in place of the originals (they go to the Recycle Bin; play counts and playlists follow) or into a folder you pick. Tags, cover and Lyra's own fields are copied.
- New: a **Balance** bar (left / right) on the equalizer, with the app's own output (double click centers it).
- New: Discord's line is a pattern (*Settings › Listening › Status line*): `{albumartist} - {title}` by default, with `{artist}`, `{album}`, `{year}`, `{genre}` too.
- New: a **LANGUAGE** field in the tag editor, filled by detection when empty (script, then common words; plain Latin titles are English). The album panel names English albums too.
- Library: choosing another version in an open album also changes its tile's cover and edition on the wall; the edition has a space after the title.
- Edition, remix and version names are capitalized in every word (Deluxe Edition).
- Disc buttons: a disc's picture counts as different only when it looks different (the same picture saved twice no longer does).

## 2.55.0

- Fix: build error in the album wall (a run of text has no Opacity).
- New: a heart on the artists tab of the left panel keeps only the **favorite artists** in the list.
- New: an album's menu has **Play only favorites** (replaces the queue) and **Add only favorites to queue**.
- Docs: README brought up to date.

## 2.54.0

- New: **Detect editions** (Settings › Library, off by default): an edition named in an album title ("(Deluxe Edition)", "(2011 Remaster)", "Japanese Edition"...) goes to the Edition tag and is shown small in parentheses after the album's title on the album panel and in the library (none for a standard edition); a song's "(Remix)", "(Live)"... goes to its Version type and shows small after the title. Applies when the library is next loaded.
- New: the album panel names the **album's language** under its artwork (its LANGUAGE tag, else guessed from the titles' script); a switch in Settings.
- New: **Fill sort tags** (Settings › Library): saving tags fills empty sort tags from their names.
- Change: the first letter of tag values like Cover, Remix, Live, release types and editions is capitalized in the album panel, the library and the artist info.
- Change: the edition buttons no longer glow; the chosen one keeps its colored outline.
- Change: Discord shows one line, "Artist - Track" (the album is no longer repeated).

## 2.53.0

- Fix: AcoustID refused the search with a 400 (the trace's "acoustid: 400"): the lookup is now sent as a form post, and when AcoustID refuses, its own reason (for example an invalid API key) is shown in the picker and written to the trace.
- New: in the artist info, covers and remixes by others **play with a click**; a right click offers Play and **Remove from this list** (kept in version_exclusions.json).
- Change: Discord's line under the user's name reads "Artist - Track" (the profile card still says "Listening to Lyra").
- Fix: the disc pictures appear for every disc when any disc's picture differs, and a click shows that disc's picture at once.

## 2.52.0

- Fix: **searching MusicBrainz by sound** never worked: the bundled fpcalc is an older one that doesn't print JSON, and its answer is now read as plain text (this is why a second search found nothing).
- New: the **listening stats page**, wide and in cards: four numbers (with the change from the period before), top artists and albums with covers, listening by month, when in the week you listen, top songs. A button (and a setting) turns the covers off.
- Change: the tag editor's **Category** is a normal field again, with quick-pick buttons under the artwork for Category, Release type, Edition, Media type and Version type (listing what the library already has), and a **filter box** for the fields.
- Fix: disc pictures under a multi-disc cover appear only when the discs' pictures really differ (compared by their pixels), one for each different picture.
- Change: Discord's status reads "Listening to <song title>".
- Change: the artist card over the albums: no play counts, three top songs in a list, "More about this artist" at the right edge, and a line instead of a card.
- New: the artist panel lists **covers and remixes by other artists** of their songs.
- Change: the Tools menu (and other long menus) is taller before it scrolls.

## 2.51.0

- Fix: *Search MusicBrainz* in the tag editor did nothing, and the release picker went blank when searching again (by fingerprint or another source).
- New: the picker shows what is happening: ⟳ searching, ✓ found N releases, ✗ nothing found or why it failed (no AcoustID key, fpcalc missing, offline).
- Change: **disc buttons** are small outlined pictures of each disc's own cover (no numbers), and work on every multi-disc album.
- Change: Discord shows the **song's title** after "Listening to" (not the application's name). Covers: your album art is uploaded once to Imgur (your own client ID, Settings › Listening), with Deezer as the fallback.
- Change: searching the tags of songs **already in the library** no longer adds them to New music. Choose in *Settings › Library › Library tag search*: the release picker, or a separate **Tag lookups** page (Tools menu).
- Change: the artist panel's covers row is now **Discography** (no hover names).
- New: **card over the albums** when you pick an artist on the left panel: heart, country and years, biography, most played songs and credits; turn it off in Settings › Listening › *Card over the albums*.

## 2.50.0

- Fix: the build error in Settings (the Last.fm / Discord toggles on the TV).
- New: **release picker** — when a lookup finds several releases, a transparent card lists them on the left and shows the release under the mouse on the right (cover, date, label, formats, genres, every song); a click picks it. The same picker serves the tag editor and the new-music review. From it you can search again by tags or by sound, on MusicBrainz, VGMdb or Discogs, with other names, or with a link.
- New: **AcoustID fingerprint search** — find a release by what the first song sounds like (the tag editor's *Search MusicBrainz* menu, the review's search menu, and the TV lists). *Name by sound* is gone from the desktop tag editor, replaced by *Search MusicBrainz ▾ › Search Using Tags / Search With AcoustID Fingerprint*.
- New: **MusicBrainz cache** — searches (a week) and releases with their covers (two months) are kept on disk: picking between versions again never downloads them again.
- New: the new-music review shows the folder the music comes from and the folder it will go to (per release too), with two toggles: *delete the originals* (move instead of copy) and *delete refused releases* (to the Recycle Bin instead of `_Refused`).

## 2.49.0

- New: **Listening history.** Every song played past its half is kept in a history on this computer (`listens.jsonl`).
- New: **Listening stats** (Tools › Listening stats; on the TV in Settings › Listening): songs played, time listened, top artists, songs and albums for 7 days, 30 days, a year or all time, and the last 12 months.
- New: **Last.fm** (Settings › Listening): scrobbles and "now playing" (kept and sent later while offline), loved songs synced, and your Last.fm history imported into the stats. You type your own API key and secret; the password is used once to sign in and never kept (only the session key, encrypted for your Windows user).
- New: **Discord Rich Presence**: the song playing (title, artist, cover, time elapsed) on your Discord profile, taken down while paused. You paste your own Discord application ID in Settings › Listening; it can be turned off.
- New: **Artist panel** (right-click an artist › Artist info; on the TV in the track's menu): a heart, biography, country and years, credits (what they wrote, conducted or are featured on), their most played songs and albums here, and the covers of their songs. Each section can be turned off in Settings › Listening.
- New: **Disc buttons** under the cover of a multi-disc album: a click shows that disc's own cover and the card takes its colors (Settings › Album: *Disc buttons under the cover*).
- New: **Uploads** tab in Find Music (Soulseek): who is downloading from you, with progress, cancel, and *Ban* / *Allow again*; finished uploads are kept in a history that can be cleared.
- New: **Ctrl+Shift+C** puts every open card back in the middle of the window.
- Change: the song-version chip is no longer shown on the original recording, only on its other versions.

## 2.48.0

- New: a song with other versions shows a small chip with its kind (Live, Remix, Original…) after its title, on the desktop album page and on the TV lists. Turn it off in *Settings › Library* (Version chip on songs).
- New: TV album versions are rows like on the desktop: edition, then medium, then format (↑ ↓ between the rows, ← → in a row, A to choose); a row with one choice is hidden.
- New: **Name by sound** in the TV tag editor's options (it was desktop only).
- Fix: a mostly black cover with a small red detail (King Crimson's *Red*) gets a red highlight: the cover's most vivid color is found even when it is a tiny part of the picture. Black and white covers keep a neutral highlight.
- Fix: choosing several albums to edit together includes every bundled version of each album (before, only the first version's songs were changed).
- Build: the Android app's Gradle output is saved to `build-android.log` (the errors are listed when it fails).

## 2.47.4

- Fix: black and white (or faintly tinted) covers no longer get a green or other made-up highlight and card tint: a cover with no real color has a neutral highlight.
- New: the highlight is the cover's most vivid color even when it is a small part of it (a mostly black cover with one red detail has a red highlight on the album panel and in the interface).

## 2.47.3

- Fix: changing or removing an album's artwork now refreshes the covers of every version in the bundle (the bundle showed the old picture of another version).
- Fix: Remove artwork works again for albums whose cover was already kept this session, and the disc-artwork lookup is refreshed after any cover change (songs kept borrowing the old picture).

## 2.47.2

- Fix: changing an album's CATEGORY in the tag editor now moves it to that category right away (it stayed in the old one until the library was loaded again).

## 2.47.1

- **Version buttons in levels (desktop):** editions first; under them the media of the chosen edition; under those the file formats of the chosen medium. A level with one choice is not shown, so an album with a single edition and medium shows just its formats.
- **New Music:** the tracks of a release chosen in an earlier session are fetched again when it is opened, so songs can be moved by hand there too; the song's ⠿ handle and a short how-to make the drag clearer.

## 2.47.0

- **New Music:** drag a song onto another to swap which track of the MusicBrainz release each one is, or click the match under a song to pick any track (or none) — the tags of each follow.
- **Complementary accent** now applies to the whole interface (every screen and desktop mode).
- **Version buttons:** with "Buttons show only the edition", a bundle that differs by edition shows just the edition (the plain one "Standard"); a bundle that differs only by medium or format still shows that.
- README: album bundles and song versions; the installer's version follows the app's.

## 2.46.0

- **Soulseek:** downloads not finished when the app is closed go on when it opens again (the part of each file already there is kept).
- **Different Versions:** renamed, no count, opens as a sub menu beside the row. Copies of a song in one album's bundle (Deluxe and Standard) are no longer linked automatically; a link made by hand is kept. A song with no kind is shown as "Original".
- New setting: complementary highlight (the opposite color of the cover's on the wheel).
- Version buttons: thicker outline, a glow when chosen, a lighter and more colorful chosen background.
- New Music window: stays wholly inside the app window (a position saved for the smaller card no longer cuts it off).

## 2.45.0

- **New Music window:** bigger; the list's width can be dragged (kept for next time); each release can be folded to its title, with Collapse all / Expand all; the source folder is shown on each release and in its details.

## 2.44.1

- Fixes the build (TV "Join with another" saving the settings).

## 2.44.0

- **New Music:** drag one release onto another to join them (the songs the tagger split from one album become one entry; its MusicBrainz match is made again). A filter box narrows the queue by album or artist.
- **TV:** "Join with another" in the album's tagging options: type part of a name, pick the album, then say how this one differs (edition or medium).
- **Versions of a song:** new tags "Version of" and "Version kind" (remix, instrumental, live, cover). Where they are empty the title is read ("Song (Remix)", "Song - Live"); the tags win. A song's menu (desktop and TV) lists its other versions.

## 2.43.2

- Video: the picture shape you choose (e.g. 16:9 for a DVD that says 4:3) is remembered for that video and applied when it opens again.
- Video: discs are watched for shape changes the whole time they play, not only the first seconds.

## 2.43.1

- "Buttons show only the edition": the plain edition now reads "Standard", not "Standard · CD".

## 2.43.0

- Editions: "Normal" is now "Standard"; the Join-as menu lists the editions already in your library first, and you can still type one.
- New setting: version buttons can show only the edition ("Deluxe"), not the medium and format ("Deluxe · Digital").
- Right-clicking a version button opens that version's own menu (edit its tags alone, play, remove).
- Highlights: Dark and Light desktop looks now follow the album-color accent too.
- Video: the trace now records what the player says about the picture shape (size, pixel shape), to pin down the aspect glitch.

## 2.42.0

- **Album bundles:** the versions of one album (same name and artist) are listed once, with a button for each version in
  the open album — in the desktop panel under the artist line, and in TV mode as a row above the songs (← → and A on it,
  or the previous/next song shortcuts anywhere on the page). A version is told apart by its **release version** tag, its
  **media type** and its **file format**; each of the three is switched on or off separately (Settings › Library,
  all off by default: nothing changes until you switch one on).
- **Release version tag** (`RELEASE VERSION`: Japanese, Deluxe, Normal…): in the tag editor of both modes, also for several
  albums at once.
- **Join with another** (an album's right-click menu, desktop): pick the album from a searchable list, then "Join as" a
  release version (presets or your own words) or a media type; its songs take that album's name and artist and the tag
  that tells them apart, and the reason is switched on.
- **Version folders:** organizing an album with a release version other than Normal puts it in its own folder,
  "Album - Deluxe" (switch in Settings › Library); `%version%` is a pattern field too.

## 2.41.1

- **Works' colors are back as they were:** choosing a recording recolors the panel as before 2.41 (the light/dark clamp was
  my addition and is gone; it stays only for a disc's cover).
- **Highlights follow the cover:** the song playing, loved hearts, stars and the line sung use the cover's vivid color (the
  artist line's), not the look's default blue.
- **A disc's artwork reaches every song of the disc:** a song with no artwork of its own takes the one of the first song
  of its disc (same album, same folder) — in the playback bar, Now Playing and the album panel. The covers kept for
  multi-disc songs are read again once.
- **Shape of a video:** asked every second for up to a minute, until the disc has said its pixel shape and held it;
  the picture's room is laid out again whenever the shape changes.

## 2.41.0

- **Videos' shape:** the picture's room is nudged by a pixel and back once the video says its shape (and again after the
  few seconds of asking) — what a change of mode did by accident. The VLC window settings added in 2.40 are gone.
- **Esc in the Videos tab works again** (hides the video, goes back a level): my card-closing code swallowed it.
- **New music:** "Clear the list" takes every album off the queue without refusing anything (the files stay, and a new
  look finds them again); "Bring back refused" moves the `_Refused` folder's songs back to the new-music folder and looks
  again. "Refuse them all" is still there, in the clear menu.
- **Name by sound:** each match also has "Search MusicBrainz for…", which opens the usual MusicBrainz choice with that
  artist and album.
- **Soundtrack kind (score / licensed):** it is in the editor for every soundtrack, also when several albums are edited,
  and it showed late because the library list never carried it: fixed.
- **Works:** choosing a recording now updates the year, media type, songs, time and format badge, and its colors no longer
  rebuild the panel (that lost the recording chosen) or replace the album's remembered colors.
- **Mini mode:** an album page's background came from the previous page's song list; it now comes from the album itself.
- **Disc titles are romanized** (after the title in the album panel; a "Disc title (romanized)" field in the tag editor).
- **Disc covers:** an album of several discs shows the cover of the disc whose song you choose or play (fading), with the
  card's colors following (Settings › An opened album › Disc covers).
- **Floating lyrics** close with the app, and have their own romanization switch ("Romanized Lyrics in Floating Lyrics").
- Left panel search stays while its right-click menu is up (held two seconds around a right click as well).

## 2.40.0

- **Naming a song by its sound (AcoustID):** fpcalc now ships with Lyra, so "Name by sound" in the tag editor listens to
  the song and offers what it matches; the one you pick fills the fields. It needs a free key from acoustid.org, in
  Settings › Tags.
- **Refuse every album** in the new-music queue at once, each one left where it is and not offered again. That window
  is also dragged by its heading now.
- **A right-click menu no longer closes the left panel's search** (its own window counted as a click away).
- **A disc's real shape is asked for again for a few seconds after it starts,** instead of once: an anamorphic DVD no
  longer plays 4:3 until you switch modes.
- **The desktop videos page** shows each artist's own photo from the music library, and romanizes the name on the first
  line only (it was trying to romanize the whole caption, count and all, so nothing showed). Mini mode's video library
  does both too.
- The album menu now acts on every chosen album even when the one right-clicked is not among them, and the trace says
  how many albums a menu and an edit were given.

- **A soundtrack says which kind it is:** "Original score" or "Licensed soundtrack" in big letters on the right of its
  panel, beside the songs and the time — a tag of its own, filled in when tags are downloaded (VGMdb's classification)
  and editable in both tag editors. Switchable in the settings.

- **The plugins' windows float too** (Find music, the media server), dragged by their heading like the rest.
- **Esc closes whichever card is open** from anywhere in the window: now that they float, the keyboard is usually down in
  the library behind them, and their own Esc never heard it.
- **No more downloading pictures the app already has:** a video artist's tile uses whatever the music library saved for
  them (their photo, or their background as a last resort) and downloads nothing.
- **The desktop's videos page shows romanizations** after names, small and faint, and is drawn again when a new
  romanization arrives (it is its own page, not the TV one, which is why it had none).
- **The quick search's row menu is a window of its own now,** which is what lets Windows frost it like the search card.
- **The small floating video keeps the video's shape:** the shape is read from the video itself when the picture is lent
  to the mini player, and VLC is told to keep the source's shape instead of filling its window.
- **Mini mode:** an artist's, composer's or franchise's page uses the picture already saved for them, and an album's page
  its own artwork (the playing song's cover was showing instead).

## 2.39.0

- **The floating cards drag now, for real:** every panel sets its own transform when it opens (the card rises in), which
  threw the dragging away. The card is moved by a wrapper of its own instead.
- **The quick search's row menu is glass too,** the same frosted card as the search box, rounded the same way.
- **The floating lyrics stay out of Alt+Tab** and are named "Floating Lyrics in Italic" in the settings.
- **A lossless file's badge shows its sample rate only** (FLAC · 96 kHz); the bitrate is there only when the rate is
  unknown.
- **The video library gets the music library's photo for every artist,** downloading the missing ones in the background,
  and shows romanizations beside video titles, shows, sets and collections — small and faint, as the artists' already were.
- **Mini mode:** the period and release buttons show plainly which one the keys are on, their sides fade like the rest of
  the app, and a game, film, show or anime in the soundtracks tab opens its own albums (it was playing a song from the
  modern tab's list instead).
- **Mini mode's background follows the page:** an opened album's artwork (a work: the recording being shown), or the
  artist's, composer's, franchise's or title's picture, and the playing song's again on the way out.

- **Fixes from the first round of 2.39.0:** the right-click side menus, the floating cards, the genre manager's
  Hierarchy and the quick search's menu all behave as they should now (below).
- **The right arrow in the quick search opens an artist's albums or an album's tracks again,** as it always did; on a
  song it opens that song's queue options. The menu is the quick search's own card, drawn beside the row, and a right
  click opens the full one. It could not open at all before, because the list was rebuilt first and threw away the row
  it was meant to sit beside.
- **The floating cards really drag now:** a heading with no colour of its own felt no mouse, and anything with a hand
  cursor counted as a button. The heading also shows the move cursor while the pointer is over it.
- **Genre manager:** the two tabs are no longer drawn faded and struck through, the Hierarchy's buttons work (the
  button already had a click of its own, which swallowed ours), and "At the top level" is written out instead of its key.
  "Rename a genre" in the Joining tab was dead for the same reason, and works again.
- **The visualizer in the controls shows up:** as a sibling of the strip it was hidden behind the strip's own colour, so
  it now lives inside it, under the buttons.
- **Artist pictures are small enough to browse:** several rows at a time, with a scrollbar in the theme's colour.
- **The gold lossless badge turns dark gold on a pale or yellow cover,** instead of disappearing into it.
- **A shortcut for the settings** (Ctrl+comma by default), in the Keys tab with the others.
- **Every floating-lyrics setting is in the desktop settings too** — show, shortcut, shadow, size, width — plus italics.
- **A work's panel takes the chosen recording's own colours,** and mini mode has the same release buttons over a work's
  tracks: dragged sideways, walked with ← and →, chosen with Enter (↑ from the list goes up to them, ↓ comes back).
- **Mini mode's period buttons** are dragged sideways too, and walked with the keys the same way.

- **The side panels of a right-click menu clear the menu's edge,** with a gap between the two.
- **Artists' pictures and backgrounds come from the same sources:** Discogs and TheAudioDB's photos count for a
  background too (cropped), as Deezer's already did.
- **The big desktop cards float now** — the settings, the tag editor, the lyrics editor, the equalizer and the genre
  manager. The library behind them stays usable, a click away no longer closes them, each is dragged by its heading and
  opens again where it was left. Esc and its ✕ still close them.
- **The tag editor's groups fold away:** a click on a heading hides its fields, and each group remembers whether it is
  open.
- **Save artwork…** in both tag editors: the album's picture written out as a file, where you say.
- **Quick search:** → opens the row's queue options (Play next · Add to queue), a right click opens everything that can
  be done with it, and a name in another script shows its romanization under it (switchable).
- **Banned pictures can be allowed again:** they stay at the end of the artist's pictures, faded, with "Allow it again".
  A switch in the settings hides them.
- **The visualizer** can sit inside the controls strip, run out mirrored from the middle, and grow from a middle line
  instead of standing on the floor.
- **A work on more than one release** shows a small card for each at the top of its panel; clicking one shows just that
  recording's tracks.
- **Classical in the Now Playing page:** a switch between the composer and who plays it, as soundtracks switch between
  the artist and the game or film.
- **The floating lyrics:** the line being sung on its own over every window, dragged anywhere and left there, with its
  own shortcut. The wheel over the words resizes them; a right click closes them.
- **The lyrics editor has the song's own bar,** so a click or a drag anywhere on it jumps there while you write the times.
- **Where tags come from** can be switched per site (MusicBrainz · VGMdb · Discogs): a site that is off is skipped.
- **Genre manager:** two sides now — Joining (as before) and **Hierarchy**, where every genre shows the genre it is part
  of, with the children under their parent, and a rule for whether a sub-genre's songs count under the parent too.
- **Video artist tiles use the music library's photo of the artist** when the videos have none of their own.
- **Mini mode:** classical keeps Composers · Albums · Works, with the periods as buttons over the composers; soundtracks'
  third tab is now the games, films and shows, each opening its albums.
- **Android:** lyrics with no times open straight in tap-to-sync, and the editor's row of tools scrolls instead of
  squeezing.
- A video's shape is worked out again for each video, instead of keeping the last one's, and the trace says which shape
  is being used and where it came from.
- The trace now names the folders when tags are written.

## 2.38.0

- **Side panels open beside the row again:** to the menu's right, level with the row they belong to, and on the left
  only when there is no room on the right.
- **Choosing an artist's picture or background works in desktop mode:** the pictures found now show in that window.
  They were opening in the TV window, which is hidden there, so nothing happened.
- The album art at the panel's edges is back to its usual size: a short release's panel is exactly as tall as the art,
  so it meets the top and bottom edges; a long one keeps the art that size at the top.
- "Download lyrics again" is gone, and the "No Lyrics" tag is only in the Lyrics menu now.
- **Play Album, Shuffled Play, Add to Queue and Play Next** are the names everywhere: works (Play Work), performers,
  franchises, titles (games, films, shows, animes) and discs (Play Disc) too.
- "New playlist with this" is now **Create New Playlist**.
- **Mini player:** an artist with a single video gets a card of their own, which opens their page.
- **Right-click menus, fixed:** they open where you clicked and stay there (near the foot of a long album panel they
  used to flip up and to the left); ↑ ↓ and Enter work in them (a see-through menu is a window of its own, so the keys
  never reached it); a row's side panel is a card of its own now, so it no longer grows the menu, shifts it, and
  flickers; and the "are you sure" after Delete a playlist opens on the spot.
- **Renames:** Play Album, Shuffled Play, Add to Queue, Play Next, Play Only This Track; "Quick Search Bar" in the
  desktop keys; Add "No Lyrics" Tag. Play All, Play All Shuffled and Add all to the queue are gone from the album and
  track options (a playlist's page keeps them).
- **A song's lyrics in one place:** a Lyrics panel beside the desktop menu row (download, download again, upload, the
  tag), and a Lyrics sub-menu in the TV tag tools. "Look up on VGMdb or Discogs" is gone — Download Tags asks them by
  itself.
- **TV menus** read with Capital First Letters (English only), and a row's "…" sits at the right instead of in the
  words. Editing tags shows the album's cover (or the artist's picture) in the corner.
- **The album panel:** with the cover at the panel's edges it now touches the bottom too, growing with the panel; the
  blurred cover behind it is cut off at the panel's edge; and the stray group heading after the grouping is switched
  off is gone.
- **The tag editor's buttons** use the full width and keep their spacing when they wrap onto another line.
- **Esc in the desktop settings** backs out a step at a time (a shortcut being chosen, then the search) before closing.
- **Enter in the lyrics editor** plays the line you picked, not three lines before it.
- **TV mode:** Find Music and Library Queue are buttons beside the search box; a genre has a Genre Options menu of its
  own (play it, rename it, the Genre Manager); a right click in the video library opens its options instead of going
  back; and a disc can open its menu or go straight to the film (Settings › Videos).
- **Any tag at all:** the "+" beside the left panel's tabs and the sort menus now list every tag your files actually
  have, not only the ones Lyra knows — picking one reads it from the files and the library can group and sort by it.
- **Groups by release type:** an artist's albums under headings (Albums, EPs, Singles, Live…), with a button beside
  the sorting and a switch in Settings › Library; in the TV mode too.
- **Album panel:** options to let the cover touch the panel's edges (square, bigger) and to fill the panel with the
  same cover, blurred (how blurred and how dark are yours to set). A lossless file's badge shows its bitrate too.
- **A "Nothing" row** at the end of each tab, for the albums with nothing in that tag.
- **Works fold away:** by composer in the desktop's Works view, and by form on a composer's TV page (Enter on a
  heading folds it).
- **Artists and performers, from the left panel:** Edit Artist Name (changed in every tag of their songs), Edit
  Romanization, their picture and background, and Clean up Tags. A tab of conductors, orchestras, soloists or choirs
  has the same, renaming that tag only. In the TV mode the artist options have the two new entries, and their tag
  entries are down to Clean up Tags.
- **Tag editor:** the fields are in groups now (Classical, Soundtrack, Romanization and translation, Sorting names,
  Other tags), and the category is a button that opens the list. In the TV mode an album's editor can show **All
  tags**, not only the usual fields.
- **Lyrics:** **Download lyrics again** and **No lyrics (never look)** on a song (both modes, in Now playing too) —
  a song marked that way is never looked up. The words can be edited or pasted whenever, lyrics or none. Lyrics with
  no times of their own can be set to stay put (Settings › Lyrics), scrolled with the wheel, with a thin bar at the
  right.
- **Animations** can be turned off for each mode on its own (Settings › Look), and **how many particles** float about
  is now yours to set (up to four times the theme's count). The mini player can have its own kind of particle.
- **Add to playlist** opens beside the menu row, with the playlists and a box to name a new one — the menu stays put.
- **Soulseek:** each file in an open folder has a tick; unticked ones aren't downloaded. (Sharing in the background
  was already there: Settings › Add-ons › Soulseek › Stay connected.)
- **The media server's converted videos** can be deleted from Settings › Add-ons (with the space they take), and from
  the desktop tools menu when that is on.
- **Removing a video** now asks: forget it for now, hide it for good (a rescan leaves it out), or send its files to
  the Recycle Bin.
- **Booklets** can be downloaded from an album's options in the TV mode; an artist's page opens their pictures with R2.
- **Organizing:** the pattern rows show what they give, so the separate "preview" rows are gone.
- **Folder and file pickers** open Windows' own dialog in desktop mode — they used to open the TV browser behind the
  window (the backup folder, the organizing root, the inbox, importing, a cover from a file).
- **The main menu's card** shows a playing video's own tags (title, artist or show, year, episode).
- **The video library** shows a romanized artist name small and faint, as the music library does.
- **Media server crash fixed** (it ended with 0xC0000005 when a phone played a video): a video's length is read without
  VLC, conversions start and stop one at a time, pictures are made one at a time — and if the server ends anyway, Lyra
  starts it again by itself (three times in ten minutes at most).
- **Renamed:** "MusicBee Mode" (an on/off switch, was "Who plays the music"), "Download Artwork", "Browse Image Files",
  "Remove Artwork", "Undo Changes", "Edit Tags", "Genre Manager", "Download Lyrics", "Clean up Tags", "Download Tags",
  "Upload Lyrics (LRCLIB)", "Ban"; the sort menu's "Custom Tag …".
- **Desktop tag editor:** **Download Tags** and **Clean up Tags** buttons (Download Tags left the album menu).
  **Download Lyrics** is in the desktop album menus too.
- **Desktop menus:** ↑ ↓ choose a row and Enter does it; a row's side panel no longer makes the menu jump back and
  forth; Esc in the "more" menus goes back a level. The tag pickers ("+" beside the tabs, opening at the left panel's
  right, and Custom Tag) are darker frosted glass.
- **Album panel:** a classical album's work sits where the hidden Favorite button is, and slides aside when it shows;
  the last star isn't cut off.
- **Lyrics editor:** while syncing, ↑ ↓ or a click on a line goes to that line; a click outside asks to save first,
  a line still being typed included.
- **Soulseek:** the download folder has a Browse… button on its page.
- **Add-ons** ask before they're installed.
- **TV mode:** "Look up on MusicBrainz" is gone from the tag menus (Download Tags looks there first); one "Find on
  Soulseek" in the album options; the genre page has no artist-like picture; composers show their works' count
  only; the artist menu's picture and background names are right again; the review's buttons are rounded squares,
  and ↑ ↓ reach every line of them.
- **Videos:** a click that brings the window to the front doesn't pause the video.
- **Any tag, found by typing:** the "+" beside the desktop library's tabs opens every tag with a search box (now also
  artist, part / act, catalogue number, key, composed, soloists, choir and disc name); the sort menu has **By a tag…**
  and **Then by a tag…** — albums and works sorted by any of them.
- **Classical album panel:** an option puts the **composer at the right**, bigger, on the line of the track count and
  time, with the period under it; another hides the artist under the songs. When every song is from one work, the work
  shows after the Favorite button (the period smaller, after it).
- **Media type and format:** options move the media type to the right, before the track count, or show it as a chip; a
  **format badge** (FLAC, MP3… — gold and gently animated for lossless and hi-res) at the right or under the cover.
- **Choose what moves:** "Organize files" and "Move the album videos home" list what would move, each with a tick —
  only the ticked ones move.
- **Lyrics:** a lyrics index, updated on every save, makes lyrics search fast; type **\l** in the quick search to find
  songs by their lyrics. Desktop Now playing's lyrics no longer flash between two lines at a line's start.
- **Genres:** **Rename** from a genre's menu in the left panel and in the Genres window.
- **Soundtracks' left panel:** rename a franchise or a kind, "Not a franchise", download the franchise's pictures,
  find the franchise or a title, its details — what the TV mode had.
- **TV mode:** **Find music** (Soulseek and other source add-ons) and **New music** in the main menu and the library's
  options; **Settings › Add-ons** lists each add-on with settings, to change them right there.
- **Mini player:** a classical album lists movement names only, under their work's and part's headers; an option shows
  albums' genre (soundtracks: type) instead of the track count.
- **Artist pictures:** the same photo from two sources (Deezer's and TheAudioDB's, MusicBee's copy) shows once — the
  biggest.
- **Desktop visualizer** is lighter: drawn at most 30 times a second, its brushes reused, and not redrawn in silence.
- **Lyra Remote** can play the video the PC is playing, in step with it (the PC's status now says which video it is
  on the media server).
- **Names:** "Love" is now **Favorite** ("Remove from favorites"); "Move into place" is **Organize files**; "An opened
  album" is the **Album panel**; the phone app is **Lyra Remote**.
- **Desktop shortcuts, settable** (Settings › Keys): volume up / down (Ctrl+↑ / Ctrl+↓), next / previous (Ctrl+→ / ←),
  stop (Ctrl+.), shuffle (Ctrl+H), repeat (Ctrl+T), **undo the last tag change (Ctrl+Z)** and **redo it (Ctrl+Alt+Z)**
  — undo keeps a backup of what it changed, so it can be redone; a new change ends the redo.
- **Album artwork:** the desktop tag editor can take a cover **from a file** (Windows' picker) or **remove** it (out of
  the songs — undoable — and the folder's cover pictures to the Recycle Bin; a hidden mark in the folder keeps another of
  its pictures from becoming the cover, until a cover is given again).
- **Ratings:** a click just before the first star takes the rating away (songs and albums).
- **Desktop categories remember where you were:** the chosen artist or genre, how far both lists were scrolled, and the
  album that was open.
- **Lyrics (desktop):** scrolling while editing stays where you scrolled (the chosen line is brought back only when it
  changes); **Open a lyrics file…** (.lrc, .txt, .srt) in the editor; **Share on LRCLIB…** in the lyrics tab's ⋯ menu
  and the song's menu.
- **Chapters:** renaming one opens its box above the chapters' button, not at the window's left.
- **Booklets:** beside "Find its booklet" in the album menu, a panel opens to look it up under other names (an artist
  and a title as MusicBrainz knows them). Desktop menus can have such side panels now.
- **Romanization in the tag editor:** Artist, Album artist, Album and Title (romanized) fields, for names in another
  script — Lyra's own romanizations (not written in the files; empty: worked out by itself again).
- **New-music review:** **Remove from the review** takes a release off the list, its files left where they are (and not
  found as new again).
- **Soulseek:** a **Downloads go to** folder setting — Windows' folder picker opens for it (empty: the new-music folder
  as before). Add-on settings of the "folder" kind open the picker everywhere.
- **Mini player:** the pin is outlined, and filled while the window stays on top.
- The album panel's songs start a little closer under the booklet's link.
- The taskbar / Alt+Tab preview card is gone (Windows' own preview again); the taskbar's buttons stay.
- **Classical works in their own shape:** a big work has a level between the work and its pieces — St Matthew Passion
  › Part One › No. 1 Chorus; Die Zauberflöte › Act I › No. 1 Introduktion; a mass's parts — named for its kind: a
  symphony, concerto or sonata has movements (I, II…), a Passion, oratorio, cantata, opera or ballet has numbers
  (1, 2…) in parts or acts, a song cycle has songs. The part comes from a new **SECTION** tag (Tag editor: *Part / act*;
  WORKPART is read too), a WORK tag ending in one ("…: Erster Teil"), the title ("Work: Part One: No. 1 …", "Act 2,
  Scene 1: …"), a disc named "Part One" / "Act II", or MusicBrainz (the work's parent's parent), and can be written to
  the tags with the guessed works. An album that is one work (a catalogue number or a form in its title: "Matthäus-
  Passion, BWV 244") now holds songs whose titles have only their own words, instead of each one becoming a work. The
  kind of work comes from the **genre** first (Opera, Symphony, Passion, Oratorio, Cantata, Ballet, Mass, Songs…),
  else the title; new kinds: Passion, Oratorio, Cantata, Ballet, Songs. Shown everywhere: part headers on the desktop
  album and work pages, TV mode's album and work pages (with "2 parts · 68 numbers"), the mini player's work pages,
  Now Playing in every mode ("St Matthew Passion · Part One"), quick search (in order), the phone remote, the control
  API (`track.work/section/movement/movementName/form/sectionNoun/itemNoun`), the media server (Subsonic songs carry
  them; `/lyra/v1/works` and `/lyra/v1/works/{id}` by recording and part), and `%section%` in file naming.
- **Classical albums by work:** an album with several works (Bach's Sonatas and Partitas) shows each work as a header
  with its movements under it, by their own names — on the desktop's opened album, TV mode's album page and the phone.
- **Tag editor (desktop):** a classical song always shows Work, Part / act, Movement and its number (and a soundtrack
  its franchise and kind), even when the file doesn't have them yet; several songs together get Part / act too.
- **Media server:** pictures are made two at a time and once each (a phone opening a page of 300 posters made the
  server stop with an access violation; "file in use" errors in the cache).
- The log's first line says the build's date ("início · 2.38.0 · build …"), to tell builds of one version apart.
- **Classical albums show the period and the genre:** the desktop's opened album (beside the year) and TV mode's album
  and work pages show the composer's period (Baroque, Romantic…) and the genre, used as the kind of work.
- **More settings edited in desktop mode:** a row of the desktop settings' *More* page that opens something (a list, a
  choice, a box to type in, a tool's menu) shows it in a frosted card over the settings, instead of switching to the TV
  mode: click a row to run it or change its value (right-click or ‹ goes back a value), Esc goes back. Only a setting
  that needs a TV screen (a remote's buttons, for one) still switches.
- **Media server: UPnP / DLNA** (music only, off by default): the library shows up on TVs, AV receivers, streamers and
  UPnP apps on the home network, by artist, album, genre and category, with seekable original files and covers. No
  password, so only the home network and Tailscale.
- **Media server: Album pictures:** the original file at full resolution (default, not encoded again), or capped at
  3000, 1500, 1000 or 600 px; apps still get small ones for their lists.
- **Lyra Remote 2.7.0: watch on the phone:** with the media server on, the phone gets its port and a sign-in from
  Lyra (`/api/phone/info` › `streamServer`, `/api/phone/stream-server`: the user and a salted token, never the
  password) and plays Atlas' films and shows and Lyra's music videos itself — the file as it is, or converted on the PC
  while it plays when the phone can't (`/lyra/v1/videos/{id}/stream?convert=1&start=…&height=…`: H.264 + AAC in
  MPEG-TS, made with Lyra's VLC, two at a time), with `/probe` (length, subtitle files) and `/subtitle`.
- **Lyra Remote: shift the lyrics' times** in its lyrics editor, as on the PC: every line or from the cursor's line on,
  by 0.1 s or 1 s steps or a number of seconds typed.
- The media server window's scroll bar sits closer to its edge.
- **YouTube music videos as a plugin:** it still comes with Lyra (`Plugins\youtube`), and `build.ps1` also makes
  `YouTube-Music-Videos-<version>.lyraplugin` to keep. Turned off or removed, YouTube is hidden everywhere (menus, the
  Now Playing button, the main menu, Tools); the file brings it back.
- **Old history removed:** the Portuguese history files (`docs/legacy`) and the README's mentions of the old names.
- **Server plugins:** a plugin with a program that runs while Lyra is open (on, allowed and set up), given the library
  (a file Lyra writes, again a little after it changes), Lyra's VLC and the video libraries; Lyra answers what it asks
  (its playlists, a song made a favorite or rated). Desktop mode: its window from *Tools*; TV mode: *Settings ›
  Sharing and control*.
- **The media server plugin** (released on its own, `plugins/server`): the music library over the Subsonic /
  OpenSubsonic API (Symfonium, Feishin, DSub, Substreamer...), with Lyra's categories as music folders, synced lyrics,
  favorites and ratings both ways, Lyra's playlists, covers, and songs converted with Lyra's VLC (Opus or MP3) when an
  app asks for a lower bit rate; Lyra's music videos and Atlas' films and shows through its own API (`/lyra/v1`). Home
  network and Tailscale by default, or anyone with the password.
- **Plugin settings** can be a choice (round buttons on the desktop, cycled in TV mode).

## 2.37.0

- **Separate albums by** (*Settings › Library and search*, and the desktop's Library page): the same title and artist
  is one album unless they differ in what you choose — nothing, the media they came from (default: a CD and a vinyl
  rip stay apart), their release type too, their edition (year) too, or their folder (CD1 / Disc 2 folders count as
  their album's).
- **Hide MusicBee** (*Settings › Player and library*, with the app's own player): every MusicBee setting and import
  hidden.
- **`.lyraplugin` opens with Lyra** even without the installer: the app registers it for the Windows user when it starts.
- **Lyra Remote comes with Lyra:** the Android app's project is in the repository (`android/`), `build.ps1` builds it
  (with Java 17 and the Android SDK) into the app's `Remote` folder and the installer, and the phone remote offers it
  at `http://<PC>:8977/app` (*Settings › Sharing and control › Get the phone app*).
- **Code signing:** `build.ps1 -SignThumbprint` signs the apps, the installer and the Soulseek plugin.
- **README:** rewritten around the features, Lyra's and Atlas'.
- **Plugins with a program of their own** ("service" plugins): the app starts the plugin's program when it's used
  (after asking once), talks to it in lines of JSON, stops it 10 minutes after the last use (never while it downloads
  or uploads) and always with the app — a Windows job ends it even if the app crashes. Their **settings** come from
  their plugin.json (text, password, switch, number), passwords kept encrypted for the Windows user.
- **Find music** (desktop mode, from Tools or an album's or artist's menu): a music source plugin's search, with the
  albums people have best first (free slot, short queue, speed), their quality (FLAC 24/96, MP3 320...), *Lossless* and
  *Free slot* filters, the files on a click, and a Downloads tab with progress, Cancel, Retry and Show folder. TV mode
  has the same in menus (Settings › Tags and files, and the album and artist options). Finished albums go to the
  new-music folder and its review.
- **`.lyraplugin` packages:** a plugin zipped under its own extension; a double-click installs it (the installer
  registers it), as does dragging it onto the app. A music source just installed opens its window to be set up.
- **The Soulseek plugin** (released on its own, `plugins/soulseek`): search, download and share on the Soulseek
  network, self-contained (no Soulseek client or .NET to install). `build.ps1` packs it; `-SkipPlugins` leaves it out.

## 2.36.0

- **Taskbar and Alt+Tab preview, redesigned:** the song's card sits on its cover's colors (the cover blurred behind),
  with whether it plays, the title, the artist, the album and year, and a progress bar with its times. A film or DVD
  gets its own card — the picture playing now (its poster before the first frame), a DVD badge, the title, the
  chapter, and the progress with the chapters marked — instead of the window. The card is drawn again every 2 seconds
  while the preview or Alt+Tab is open. A music video in front still shows the window itself.
- **Stop** joins the taskbar's buttons (shown while something plays or is paused); on a film, previous and next go by
  chapter, and a DVD adds a **Disc menu** button.
- **Memory:** the photos and fan art still saved as large PNGs are decoded three at a time (a list asking for 100 at
  once held ~500 MB outside .NET for the rest of the session); after the first time they come from their small copies.
- **Fewer refreshes:** opening Classical or Soundtracks redrew the library a second time a second later, as the same
  composers' years and soundtrack details came back again; unchanged answers no longer refresh anything.

- **`tools\commit.cmd`:** commits the project to GitHub (mltsky/Lyra-Atlas) and pushes it; `-Tag` tags the version.

## 2.35.0 (2026-12-09)

- **Option names:** about 100 settings renamed to short, plain names (e.g. "Hide bar in Videos", "Type to jump",
  "Resume videos", "File placement"), in English, Portuguese and Spanish; the ones in Title Case now match the rest.
- **Memory and speed:** artist fan art and backgrounds (1280 px PNGs) are read through small JPEG copies too, like the
  photos in lists; a song whose cover Windows can't decode isn't tried again every time its album shows; the trace's
  memory line now splits .NET's heap from everything outside it, and says which code asked for each library refresh.
- **Desktop zoom:** `Ctrl +` / `Ctrl −` (and `Ctrl` + mouse wheel) make the album covers and video posters bigger or
  smaller, 10% a step from 60% to 180%; `Ctrl 0` puts them back. Kept between sessions.
- **Hover descriptions** (artists, genres, periods, soundtrack kinds) sit on frosted, darker glass with a soft shadow, so
  they read over any cover.
- **Memory:** artist photos for the lists are kept as small copies on disk (the full photos, ~1 MB PNGs, were read and
  decoded each time a list showed them); the trace names each picture once a session; the idle compaction runs only
  when the app has grown by 60 MB since the last one (it ran every minute for hours, for nothing); mode switches close
  together compact once; the review screen lets go of its covers when closed; the garbage collector is set to conserve
  memory.
- **README:** updated for 2.35, with screenshots.
- **File activity card:** moving, copying, moving back and cleaning files — including the moves done on import — show
  a card at the bottom right (TV and desktop): the file moving and where to, a progress bar, and at the end what
  happened, with each failure and why (it stays until closed when something failed).
- **Music videos keep playing behind:** Back (Esc, B) sends a music video behind the app instead of closing it; a
  "Music video" pill at the top right (or the song's options) brings it back; its options (O / Select) close it. Moving
  it between the big window and the mini player no longer pauses it.
- **Quick search:** the shortcut is set by pressing it (TV settings, the desktop's Keys tab; the mini player's shortcut
  too); only what's behind the bar is blurred (the bar alone, rounded); Enter on an artist lists their albums, → (or ›)
  opens an album's tracks, ← / Backspace / Esc goes back; a track inside an album plays the album from it.
- **Mini player's video:** chapter marks on the seek bar and a chapters button to pick one; the pin (always on top) on
  the video; the window no longer jumps to another shape for a moment during a chapter change.
- **Desktop:**
  - The left panel's search closes with Esc or a click away; its rows fade more at the top and bottom.
  - Switching the left panel's tabs no longer rebuilds the albums (no flash of the open album's lyrics).
  - Animations: the Now playing tabs (lyrics ⇄ biography), the soundtrack page ⇄ the artist, an artist chosen in the
    left panel, the Videos page's tabs and going into (and back out of) an artist or a collection.
  - The settings' search is cleared when the settings close; More's sections show no counts.
  - *Background picture* (the cover or the artist's picture) and *Background blur* (off, light, medium, strong).
  - *Media* (CD, Vinyl, Digital…) after the type in the open album.
  - A booklet can be deleted (right click on its link; to the Recycle Bin).
  - A soundtrack's biography: the switch shows the artist's photo (round) while the title's page shows.
  - A soundtrack's own art (soundtrack-…, franchise-…) is no longer listed among the album's other pictures.
- **Genres:** a slash is part of a genre's name ("Singer/Songwriter"), not a separator; putting a genre under another
  always works now (an earlier choice for it, "At the top level" included, is replaced, and a guess never undoes it).
- **Artists' biographies are kept with the library** (library\artist-bios.json): one found is never lost when a later
  look-up finds nothing.
- **Memory:** the trace notes the app's memory every 5 minutes; over 700 MB the covers in memory are let go.
- **Android build fix** (Lyra Remote 2.6.1).
- **Desktop, after testing:** the left panel's search closes on a click anywhere outside it; the side panel's Queue ⇄
  Playlists slide; the Videos tab's kinds (DVD, music videos, live…) and going into an artist, a show or a collection
  slide in; *Background picture: Artist* shows a soundtrack's own art (its game, film or show) instead; *Background
  blur* is a 0–100 % slider. A music video opened from the desktop goes behind with Esc (the desktop comes back, with a
  "Music video" pill at the top right); O opens its options instead of switching to the TV app.
- **Memory:** a closed music video's browsers (and YouTube's TV app) are let go a minute later (they kept drawing into
  the app's memory); fewer artists' pictures are kept; the compaction runs twice; the trace's memory line says what holds
  memory (covers, artists, video pictures, browsers, the movie player).
- **Desktop, second round:** the music video playing behind is a film button among the tools (beside Tools) instead
  of a pill; the side panels open and close smoothly (the albums make room as they come, and get it back as they go);
  a new sort order fades the albums in; a genre opening in the left panel slides its sub-genres in one after another
  (the rows below glide down, and back up when it closes).
- **Moving new music:** a file still held by another program (the download app, a scanner) or playing at the moment is
  no longer left behind: it's tried again every 20 seconds (for about 15 minutes) and moved once free; moves asked while
  other files were being worked on wait their turn instead of being dropped. The activity card says how many wait.
- **Load songs into memory:** a song plays at once while the rest of it is read in the background (a long hi-res file
  held everything up until it was read whole), in 1 MB pieces instead of one huge block.
- **Memory:** when YouTube's TV app can't play a video and the embedded player takes over, the TV app's browser is let
  go at once (two browsers drawing at full size took hundreds of MB).
- **Desktop, third round:** no more zoom-in or zoom-out anywhere (settings, equalizer, tag editor, lyrics editor,
  genres, the splash, menus, the changelog, the video tiles, the mini player's change of shape): they fade and slide;
  switching between Library, Now playing and Videos no longer animates the side panel; a genre's sub-genres drop in
  from above (no sideways move) and fade away when it closes, and opening or closing it no longer rebuilds the albums;
  the music video's button comes back after a trip to the TV mode or the mini player; typing letters to jump to an
  artist works again after an import (a closed card's text box kept the keyboard).
- **Adding from the review while other files are being worked on:** the releases wait their turn instead of being
  refused (they had to be added a second time); the trace says what the import does with each step.
- **Memory:** artists' list photos are decoded smaller (220 px instead of 300) and fewer are kept, and they're let go
  with the covers when memory is high; fewer covers are kept in memory.
- **Load songs into memory:** a read past what's loaded (VLC looking at the end of the file) or a slow drive no longer
  waits for the whole file.
- **Review: edits typed and then "Add" pressed were lost** (the button didn't take the keyboard, so the box never
  sent its value): the release went in with its old tags — and was put in the folder those named. A value being typed
  is now sent before any of the review's buttons acts.
- **Desktop:** the left panel's fade-out works (a refresh during the animation snapped it shut); switching between
  Library, Now playing and Videos fades the old view out as the new one comes in.
- **Remove from Library** (an album's menu, in the TV and desktop modes; several chosen albums at once): **Hide** (the
  files stay, the library and its scans leave them out), **Move Out** (to the Removed Albums Folder, "Removed from
  library" beside the music folder unless set) or **Delete** (held in a hidden ".lyra-removed" folder on the same drive,
  to the Recycle Bin after 7 days). Each one can be undone: the activity card's Undo, or **Removed Albums** (desktop
  Tools menu; Settings › Tags and files; desktop Settings › Library › Files), newest first — picking one puts it back.
- **Look Up Tags Again** (an album's menu): albums of the library go through the review, as new music does — the release
  found, the changes shown, the cover; "Add" writes them (and moves them into place if asked: by moving, never copying),
  "Keep As Is" leaves them alone.
- **TV mode: a Genres tab** for the modern library (off until turned on: Settings › Appearance › Library › Tabs), with the
  same sub-genre tree as the desktop's: a genre with sub-genres opens on them ("All of …" first), its albums are its own
  and its sub-genres'; beside it, its description. An album's page shows its main genre and the others under its line.
- **Desktop:** typing a letter to jump to an artist works after an import (the review let go of the keyboard and nothing
  took it); periods and the soundtracks' Games / Films / Series tab have hover descriptions too; the views no longer
  cross-fade (the old rise-in is back); Esc on a song's YouTube video sends it behind without pausing it (the page no
  longer gets the key); the Videos tab's tiles have no Windows hover tip.
- **Fixes after testing:** the review's close button is a small square in its top right corner (it was a whole-width
  row); a song's YouTube video sent behind keeps playing (the page always thinks it's on screen — YouTube paused it when
  its window was hidden); Esc closes the menu that's open (Remove from Library's, any other) before anything else; the TV
  Genres tab shows the genres (turning a tab on moved the others' places, and the tab took the old one's list — the tabs
  remember their places by name now); an album page's genres: the main one under its line, the others under it, smaller
  and fainter, between the list's dots.
- **Review: the category chosen is the one used.** Choosing "Modern" for a release that looked like a soundtrack or
  classical music was ignored (only a category different from its folder's was written, and the automatic guess then
  decided); the category shown before choosing is now the one the import would really use.
- **Placing Files** (move, or copy and keep the originals) is in the desktop settings (Library › Files).
- **Classical:** switching between Albums and Works slides the new view in (Works from the right, Albums from the left).
- **Closing a song's YouTube video:** Delete, or Y on a controller (shown in the hints, with Back keeping it playing
  behind); in the desktop mode, right-click the film button for Close.
- **Taskbar and Alt+Tab:** with a video on screen (a film, a DVD, a show, a music video in front) the preview is the
  window itself — the moving picture — instead of the song's card; the card comes back when the video goes.
- **Memory:** over 400 MB with no video playing (checked every minute), the pictures kept in memory are let go; fewer
  album pages' covers and artists' pictures are kept; with nothing on screen for 2 minutes every artist's pictures go
  too; after each compaction the pages nothing uses leave the working set (what Task Manager shows).

## 2.34.0

- **Open with Lyra:** the installer adds Lyra to Explorer — *Open with › Lyra* for songs and playlists (.m3u/.m3u8), and
  *Play with Lyra* / *Add to Lyra's queue* in songs' and folders' menus. The files play in place of the queue (or go to
  its end), in the Lyra already open or a new one; several files opened at once play as one list. From the command
  line: the files as arguments, `--enqueue` to queue them.
- **Quick search:** a search bar over everything, from a shortcut anywhere in Windows (Ctrl+Alt+Space by default), the
  screen behind darkened and blurred. Artists, releases, works, franchises and tracks as you type; `\c` classical, `\a`
  artists, `\t` tracks, `\r` releases, `\w` works, `\f` franchises narrow it. Enter plays, Shift+Enter queues,
  Ctrl+Enter shows it in the app. *Settings › General › Quick search*: shortcut, size, always on top, corners, blur,
  darkening. Also `--quick-search`.
- **Album colors, more interesting:** the "Album colors" background is now a few large soft glows of the cover's colors
  over a deep base, placed differently for each album (or the old gradient). How the colors are picked — the palette,
  the main color in shades, vivid, deep — is a setting too (*Settings › Appearance › Background*). The mini player's and
  the library pages' color backgrounds use it.
- **Lyrics edited on the phone** are saved here (`POST /api/phone/lyrics-save`), as the PC saves its own.
- **Docs:** a new README; new pages for the quick search and Open with Lyra; the desktop mode, mini player, settings,
  command line, control API and getting started brought up to date.

## 2.33.0

- **Fixed (desktop):** Esc with the album's cover shown closed the open album under it; it now closes the picture first
  (and no other key reaches what's under it).
- **Fixed (mini player):** "Watch the music video" did nothing, and a music video playing when the mini player opened
  wasn't shown: the mini player went straight back to the song. It now shows the music video (its "now playing" is the
  video while one plays). A plugin's music video action is in the mini player's options too.
- **Desktop settings search:** a box under the heading finds every setting (in every tab, and in More's sections)
  whose name, help or choices have the words typed; Esc empties it first, a tab clears it.
- **Side panels on hover** close sooner: 0.35 s by default (the setting is now in its own place, so the old 1.5 s
  isn't kept).
- **The left panel's tabs:** a line under the chosen tab glides to the next one chosen, and the new list slides in from
  the side of its tab.
- **Artist biographies on hover (desktop):** the mouse resting on an artist in the left panel shows the start of
  their biography in a bubble, as genres show their description (*Settings › Library › Artist biographies*).
- **Romanized lyrics, in every mode:**
  - The TV mode's lyrics (scroll and focus styles) show them too; the mini player's lines under the volume too.
  - Three ways: off, each line's romanization under it, or only the romanization (the original line where there's
    none) — *Settings › Lyrics › Romanized lyrics*, the desktop settings' Now playing tab, the mini player's Lyrics
    tab, and the lyrics' options (hold Y in the TV mode, the lyrics' ⋯ in the desktop mode). Its size can be set.
  - Lines with Latin words in them ("君の名は I love you") are romanized too, keeping the Latin words.
  - Kept: each word is looked up once (the romanizer's cache on disk); and **Save the romanization…** keeps a song's
    as a second file beside it (song.romanized.lrc, synced like the lyrics) — a song with that file shows it, so it
    can be corrected by hand — or **replaces the lyrics** with it (the .lrc, the song file, or both).

## 2.32.0

- **Fixed (desktop):** going back from a playlist left the side panel's list of playlists empty (a list filled while
  hidden had no room to place its rows; it places them once shown again).
- **Fixed (desktop):** double-clicking the open album's cover opened the picture and closed it at once (the double
  click's release closed it). The picture is now always shown at one size, a square as big as the window allows,
  whatever its own size or shape.
- **Banned songs** show the stop sign in the heart's place in the open album (a click lifts the ban and gives the
  heart back).
- **Fixed (mini player):** a click on the lyrics didn't move on to the next place. A click on the cover or the lyrics
  now cycles the three places: under the volume → in the cover's place → over the cover.
- **Equalizer in the TV mode and the mini player:** from the song's options (Select / O on Now Playing; in the mini
  player also a right click on the cover): on/off, the preset (← →), switching by album, this album's preset, the
  preamp and the 10 bands (← → move a band 1 dB, A puts it back at 0).
- **Music videos in the mini player:** "Watch the music video" from a song's menu (library, queue) and the song's
  options plays it in the mini player itself, which becomes the small floating video; opening the mini player while a
  music video plays takes it there too, and Y / the full screen button brings it back to the big window.
- **Taskbar preview card:** hovering the app's taskbar button shows the playing song's cover, title, artist and album
  (paused: said under them) with previous / play / next under it, instead of a picture of the window
  (*Settings › General › Taskbar preview: song card*; also in the desktop settings' More).
- **The Videos tab's highlight** moves like the music library's (the poster under the cursor is framed with the
  selection's motion: pulse, wave or sweep).
- **Genre descriptions (desktop):** the mouse resting on a genre in the left panel shows a bubble describing it, from
  Wikipedia (in your language when there is one, else English), kept on disk; right-click a genre to write your own or
  search again (*Settings › Library › Genre descriptions*).
- **Side panels on hover (desktop):** the left panel and the side panel can hide when the mouse leaves them and come
  back at the window's edge, after a time you choose (*Settings › Side panel*).
- **The mini player's settings, tidied:** six tabs (Look, Menus and keyboard, Now playing, Lyrics, Window, Behavior),
  each from the most used setting to the least; the separate "lyrics over the cover" switch is part of the lyrics'
  place.
- **The desktop settings' More tab** has submenus: a list of the sections first, a click opens one (and its own
  submenus), ‹ goes back; its sections are plain titles, like the other tabs, not colored capitals.

## 2.31.0

- **Fixed: the desktop mode breaking after hovering an album** (the open album's stars animated their width from
  "Auto", which threw on every frame; the letter keys and more stopped working).
- **Dropped music that's still busy** (the copy just made, a tag reader, the antivirus) is moved into place after a few
  tries instead of failing.
- **Playlists:** songs are dragged into a new order; "Remove" takes one out; a playlist opens sliding in from the
  right and going back slides the list in from the left.
- **Banned songs:** *Ban (always skip it)* in a song's menu; the player skips banned songs when it moves on (in order or
  shuffled), they show a stop sign in the open album (a click lifts the ban) and are faint in the side panel.
- **Genres:** secondary genres are found after semicolons and slashes too; the left panel lists every genre of a tag
  again, or only the first (*Settings › Library › Only the first genre*).
- **The open album:** the heart sits closer to the stars; the card's colors are kept clearly light or dark (never in
  between) and its fainter texts are stronger, so they're readable.
- **Mini player:** the music video and live cards are filled (not letterboxed); the fades at the top and bottom of the
  video library are measured on the box itself, the row above shows its pictures' bottoms and names, and the edges
  fade instead of cutting; a click on the cover cycles the lyrics: none → under the volume → in the cover's place →
  over the cover.

## 2.30.0

- **Editing a playlist** (the side panel, a playlist open): a song's menu moves it up, down, to the top or the end, or
  takes it out of the playlist; Delete takes the chosen song out, Alt+Up/Down moves it.
- **The open album's heart and stars:** not rated, the stars take no room, so a loved album's heart sits where they'd
  be; under the mouse they open and the heart slides aside, and back after.
- **The keyboard follows a click:** clicking an album opens it with the keyboard in its songs (Down chooses the first;
  Left/Right still move between albums until a song is chosen). Esc, or Up past the first song, closes the album and
  goes back to the albums.
- **Secondary genres:** in a genre tag with several genres separated by commas ("Shoegaze, Dream Pop, Noise"), the
  first is the album's genre — the one listed in the left panel — and the rest are secondary genres, shown smaller under
  the genre in the open album (*Settings › Album › Secondary genres*, with *Genre in the open album* on).
- **Desktop:** an artist in another script can have its romanization typed (the artist's menu in the left panel);
  another category or another left-panel list comes in with a short fade.
- **Mini player's video library:** the music video and live tabs (grouped by artist or not) use the smaller 16:9
  cards; a part of the row above and below shows, fading, when there is more to scroll to (none above at the top).

## 2.29.0

Fixes, and the first half of batch 8.

- **Booklets show at once** once downloaded (the open album is drawn again; it took a restart).
- **The open album's songs by keyboard:** after Enter opens an album, Down goes into its songs; Up/Down and Page
  Up/Down move, Enter plays from the song (Shift+Enter queues it), Esc, Left or Up past the first go back to the albums.
- **Picking songs:** the song's texts are only redone when the song or its details change (every state message —
  a pause, the volume — redid them). Slow song changes are now written in the trace ("slow: …") to find the rest.
- **Scroll bars:** the left panel's sits exactly halfway between the rows and the letter bar; the tag editor's exactly
  halfway between the fields and the cover; the frosted lists' bars are thinner (2.5 px) and fully round.
- **Several albums at once:** Ctrl+click chooses albums in the wall (Shift+click: a run of them); the menu of a chosen
  album then acts on all of them — edit their tags together, play, shuffle, queue, add to a playlist, love, move into
  place.
- **Playlists in the side panel:** a new playlist (the + on the Playlists tab), rename and delete from a playlist's menu,
  and *Add to playlist* (or to a new one) in the album and song menus.
- **Automatic playlists:** "Recently added" and "Top 25 most played" keep themselves up to date (MusicBee's playlists
  with those names too); *Settings › New-music folder › Automatic playlists* turns it off, and sets how many songs
  "Recently added" holds.
- **Letter bars for other scripts:** names in kanji, hanja, kana or hangul go under the letter of their romanization
  (when known), not all under "•".
- **Mini player:** the lyrics' size and the background's blur strength are settings (*Look*).
- **Phone API:** lyric lines carry their romanization ("roman"), and songs their artists' ("artistRoman").

## 2.28.2

- **Move music back to its old folders** (*Tools* in the desktop mode; *Settings › Organizing* in the TV mode): every
  move into place is now written down (by hand, from the review, or as new music arrives), and can be undone — the
  last one, the last few, or all of them, newest first. For moves made before this version, a library backup can be
  chosen: each song is found in it by its tags and length and goes back to the path it had then. Songs whose old place
  is taken, or that are playing, stay; their pictures go back with them and emptied folders are removed; the library,
  playlists and queue follow.
- Booklets looked up for albums without a release id used the wrong tag for the album artist.

## 2.28.1

- **Album hearts:** the open album's heart sits after its stars and can be clicked; like the stars, it fades in under
  the mouse and stays once the album is loved (the heart before the name in the wall is gone).
- **Moving music into place from the desktop mode:** *Tools › Organize the whole library…* and an album's menu
  *Move into place*, after a question listing the first new places (asked in the desktop window).
- **Reviewing dropped music:** *Settings › New-music folder › Review dropped music* sends music dragged onto any window
  to the review, which opens once it is read (the desktop's own review, or the TV screen's; the mini player gives way to
  it). Adding from the review can also move the music into place: a tick in the desktop review, and a choice when adding
  in the TV review (remembered; also *Move reviewed music into place*).
- **Lyrics no longer jump back and forth after a click on the seek bar:** a big jump waits until the new place holds.
- **Switching modes in the light look** fades through black, not white.
- **The control panel during a video:** clicking its cover or title shows the video (not the song that played before);
  its volume bar and mute drive the video's sound; a disc's chapter name shows at the right of the title's line
  (*Settings › Control panel › Chapter name*); and the volume bar can stay out (*Volume bar always shown*).
- **Disc chapters in the mini player and the desktop mode:** after a disc's menu gives way to its movie, the picture is
  taken again where it's shown (it stayed a still frame or black), the title's first seconds before the chapter are hidden
  behind a fade, and chapter jumps fade there too (the picture lent elsewhere fades itself).
- The tag editor's scroll bar sits halfway between the fields and the cover; the left panel's, halfway between the names
  and the letter bar.
- **Mini player's video library:** music videos and live videos are smaller 16:9 cards, three across; discs and films
  are a little smaller, and the chosen one is no longer cut off at the top.

## 2.28.0

Batch 7: bugs, glitches and speed.

- **The desktop mode is lighter:** the blurred cover behind the window is blurred once, small, and stretched, instead
  of a live blur over the whole window that was redrawn with every frame of anything moving above it. The frosted
  menus took a picture of that blur each time they opened, which made them (and the equalizer) slow to appear: their
  picture is now smaller and taken just after the menu shows, so menus open at once and the frost fades in under them.
- **Video options** open over their button on the control panel, beside the chapters, instead of the far corner.
- **Disc chapters:** a jump to a chapter is hidden behind a short fade to black, with the sound held, so the broken
  frames and the stutter of a disc's jump don't show; quick presses of next/previous make one jump to the last one.
- **A disc from the mini player** starts at its main movie (its menu needs VLC's own window, so it was all black).
- **Mode shortcuts** work with an editor, the equalizer or the settings open in the desktop mode, and the mini
  player's global shortcut no longer closes the mini player when pressed in it (it brings it to the front; from the
  desktop mode it switches to it like the mini player's key there).
- **No flash when switching modes:** the desktop window and the TV window start hidden and fade in, instead of showing
  at full strength for a frame first.
- **Romanized lyrics no longer flash or jump** while their romanizations arrive: the screens are redrawn once they stop
  coming for a moment, and the lyrics are redrawn in place.
- **The mini player's particles** come back after being turned off and on again.
- **The song playing is marked again** in the desktop library when its window comes back.
- **Organizing:** when an album's folder is emptied, everything that goes with the album follows its songs (all of its
  pictures, soundtrack.json and its pictures, PDF booklets, the Booklet/Scans folder), so no stray files are left.
- **Memory:** the high-resolution album wall uses 480 px covers instead of the album page's 1200 px ones (about a
  sixth of the memory each), fewer small covers are kept, the memory is compacted after a mode switch, and with every
  window hidden or minimized for two minutes the covers in memory are let go.

## 2.27.0

Batch 6: quick fixes and small features.

- **ImageSharp removed.** Its fixed versions (3.2 and 4.x) refuse to build without a Six Labors license key. Pictures
  from outside (artist photos, downloaded covers, the phone's small covers) are now read, shrunk and saved with
  Windows' own codecs; they are still decoded whole, without color profiles, and oversized ones are refused first.
  WebP and HEIC pictures need Windows' free extensions for them (usually already installed).

- **Project notes:** `CLAUDE.md` (the rules, conventions and design choices to follow when changing the app) and
  `Context.md` (where the project stands: versions, recent work, the queue).
- **Desktop library**
  - No Windows tooltip over the covers or the left panel's names (the name is already there).
  - A button beside the library's heading hides the left panel (the albums take the whole width) and brings it back;
    also *Settings › Library › Left panel*.
  - Less room between the left panel's "All …" row and its search box.
  - **Love albums:** from an album's menu; a loved album has a small heart before its name.
  - The open album: its cover can be hidden (*Settings › Album › Cover in the open album*), and it can show its genre
    where the rating was, the rating moving after the title (*Genre in the open album*).
  - A **double click on the open album's cover** shows the picture at full size, darkening the window, with its size in
    pixels (a click or Esc closes it).
- **Genres:** "Put under…" opens a list that scrolls and can be searched (type to narrow it; arrows and Enter work).
  Putting a genre under a "new" genre that already exists puts it under that one.
- **Chapters (videos):** the list opens over the control panel, a little above it, and a long list scrolls; a right click
  on a chapter renames it (the box opens at the left, over the bar); a click anywhere else closes the menu, even over the
  video.
- **Short messages** in the desktop mode can be turned off (*Settings › Window › Short messages*).
- The queue's heart is always shown (loved songs in the accent color).
- **Booklets:** albums without a MusicBrainz release id are looked up by their artist and title; a close match with a
  booklet on the Cover Art Archive is used.
- **Mini player's video library:** two rows of two, as large as the window allows, the name and details under each
  card; the top and bottom only fade when there is more to scroll to.
- **Phone:** the artists' names in Latin letters are sent with the songs, for the remote's artist list.

## 2.26.1

- **ImageSharp 4.1.4** (was 3.1.7): fixes the seven security advisories the build warned about. They have no fix in the 3.x line; 4.1.2 is the first fixed version.

## 2.26.0

Adding music:

- **Drag and drop:** songs or folders dropped on the window (TV or desktop mode) are copied into the new-music folder and go through its usual steps (review, tags, cover, lyrics, organizing). Add-ons dropped are still installed.
- **The review shows the covers' sizes:** the original's and the new one's, in pixels (MusicBrainz's new one: its preview's size, the full one is bigger).
- **MusicBrainz booklets:** new music with a MusicBrainz release gets its scanned booklet (and inlay, tray, back) from the Cover Art Archive, in a "Booklet" folder beside the songs (*Settings › Tags and files*, with the new music's lyrics). For music already there: *Find the booklet* in an album's menu (desktop), or *Find booklets for the library*.
- **Soundtracks organized by kind:** the soundtracks' default folder pattern is now kind › game, film or show › album (`Games\Halo 3\Halo 3 Original Soundtrack\…`), with the new `%soundtrackkind%` (Games, Movies, TV Shows, Anime) and `%soundtracktitle%` fields. A pattern of your own stays as it is.

Desktop mode:

- **More settings:** a *More* tab with the app's other settings (General, Library and search, Tags and files, MusicBee, Add-ons, Sharing, Player, Videos, Advanced). A value changes with a click (a right click goes back); a tool or list opens in the TV mode's settings, on that row.
- **Cover search in the tag editor:** a cover clicked is only chosen: it shows big at the right with its source and size, and *Use this cover* downloads and applies it.
- **Theme menu:** "Theme" and "Control panel" headings; the control panel's options are simply Deep colors, Bright colors, Light colors, Light and bright, Plain.
- **Left panel:** Esc leaves its search box (the names found stay); its search finds names in other scripts by their romanization; its scroll bar sits a little further right.
- **Video library:** Esc (or Backspace) goes back a level (out of an artist, a show, a set).
- **Chapters:** the rename box opens a little higher and to the right.
- **DVD covers:** a whole sleeve scanned (back, spine and front side by side) shows its front in the control panel.
- **The tag editor's** scroll bar sits a little further right.

Mini player:

- **The keyboard** isn't cut off any more (2.25's fuller darkening pushed it past the card's edge).
- **Albums tab:** under each album, only its artist.

## 2.25.0

Desktop mode:

- **Left panel search:** its icon sits under the tabs, and the box opens beside it on the same line (rounded, hidden until the icon is clicked). Typing in it no longer jumps through the library.
- **Love artists, composers and franchises:** right-click one in the left panel; loved ones show a ♥.
- **More room** between the letter bar and the left panel's scroll bar.
- **The soundtracks' grouping by kind** in the left panel is gone again (as before 2.24).
- **Control panel colors** in the look menu: deep, bright, light, light and bright, or plain.
- **The tag editor** shows the cover at the right of the fields, with its size in pixels and where it is (in the file, or the folder's picture).
- **Chapters:** a chapters button in the control panel while a video with chapters plays: jump to one, or rename them (kept in the library only; the TV mode's video player has the same in its Chapters menu).

Everywhere:

- **Biographies** are the main artist's: "A feat. B", "A (ft. B)", "A featuring B" and "A with B" look up A (names like "Simon & Garfunkel" stay whole).

Mini player:

- **The search's (and the menus') darkening** covers the whole card, out to its rounded edge.
- **Video library:** the cards fill the page (as many rows as fit), and the chosen one's name and details sit at the bottom.

## 2.24.0

Library (desktop mode):

- **Genres and sub-genres:** the Genre tab lists each genre with its sub-genres under it (Pop › Art Pop, K-Pop, Synthpop; Electronic › House, Techno…). They're guessed from the names (a genre ending in another's name, or a known family); a click on a genre opens it and shows its albums and its sub-genres' albums. Right-click a genre: put it under another, at the top level, under a new genre, or back to the guess. *Settings › Library › Genres and sub-genres.*
- **Classical works as a list:** the Works view is text only, grouped by composer, each work with its number of recordings; a click opens its recordings and movements under it.
- **Second sort:** the sort menu has "Then by" (and its own reverse order).
- **Search in the left panel:** a search icon beside its tabs (can be turned off).
- **Romanization** small after names in other scripts in the left panel.
- **Soundtracks in Now Playing:** a second picture beside the artist's photo switches the biography to the game, film or show the soundtrack is from (its picture, year, kind, studio and story) and back.

Everywhere:

- **Romanize lyrics** (*Settings › Romanization*, and the desktop settings' Now playing tab): each line of lyrics in another script gets its romanization, small, under it.

## 2.23.0

Modes:

- **The modes' shortcuts only go to their mode:** pressed in the mode it opens, nothing happens (the desktop shortcut no longer goes back to the TV mode, the mini player's no longer closes it).
- **TV shortcut while a video plays in the mini mode** (*Settings › Mini player › TV shortcut keeps the video*): on, the video goes on in the TV mode's player; off (the default), the TV mode opens on its main menu.
- **The mini player's normal interface ⇄ its video:** a quick fade and grow instead of a jump.

Mini player:

- **Library:** Page Up and Page Down jump to the previous or next letter; ← → change the tab, and past the last (or first) tab, the category.
- **Periods instead of works** (*Settings › Mini player*): classical's third tab lists the periods, each with its composers.
- **Video library:** in columns (two rows in view, fading at the top and the bottom; ↑↓ move by rows, LB/RB change the tab), grouped by artist (music) or collection (films); the videos of one set (a DVD's discs) are one card. Back leaves a group.
- **Lyrics** (*Settings › Mini player › Lyrics*): the cover with the line sung under the volume bar, the lyrics over the cover, or in its place; and the line under the volume bar can be turned off.

Phone:

- Classical songs carry their composer's period, for the phone's Periods tab (Lyra Remote 2.5.1).

## 2.22.0

Desktop mode:

- **Keyboard in the library:** the arrows move a cursor over the albums (a ring around the cover), Enter opens the album (Shift+Enter plays it), Page Up and Page Down jump to the previous or next letter (by artist, or by title when sorted by title), Home and End go to the first and last album.
- **Letter bar** down the side (*Settings › Library › Letter bar*): beside the albums, beside the artists' panel, or off. The letters that have something are bright; a click jumps there.
- **Albums that didn't show** until another tab was clicked: the library now refreshes when it was changed or finished loading while the view was hidden (desktop and mini mode).
- **Gallery:** a picture opened darkens the whole window, not only part of it. The pictures' sources can be hidden (*Settings › Now playing*, or the picture's menu). Pictures found are kept for good instead of downloaded again every week; *Look for pictures again* (the picture's menu) searches anew.
- **The biography's photo** is the same as the artists' list and the TV mode's (the one you chose first).
- **The bar's cover** shows the whole picture: its frame takes the picture's shape (DVD covers and posters taller, video frames wider).
- **The side panel**, closed after being resized, gives its room back to the library.
- **Slower, smoother fade** into and out of the desktop mode, without the zoom.
- **New start card:** larger, sharper (the new Lyra/Atlas icons at full resolution), with a glow and a moving light on the progress bar.
- No "keeps playing" message when a video goes to the background in the desktop mode.

Everywhere:

- **Single discs** don't show a "Disc 1" heading even when tagged "disc 1 of 2" with the other disc missing.
- **Hub and Top Shelf menus** show the video playing (title, artist or show, year, picture, progress) in their Now Playing panel.

## 2.21.0

New names:

- **Music Player is now Lyra, and Media Center is now Atlas**, each with a new icon (Lyra: a sound wave; Atlas: an orbit). The Android remote is now Lyra Remote (2.5.0). The programs are **Lyra.exe** and **Atlas.exe**; the installer removes MusicPlayer.exe, MediaCenter.exe, their shortcuts and their start-with-Windows entries. Settings, libraries and the MusicBee plugin stay where they were (`%AppData%\HtpcPlayer`, `%AppData%\HtpcMovies`, `mb_HtpcBridge.dll`), so nothing needs setting up again. The control API's `id` stays `music-player` / `media-center`; its `process` is now `Lyra` / `Atlas`.

Sound:

- **Find the best ASIO settings** (*Settings › Sound*, with ASIO chosen): the app asks the driver what it runs at and matches it: the driver's own sample rate (no rate switching or resampling inside the driver), its sample size, and a buffer a little over the driver's. The driver's details go to trace.log.

## 2.20.3

Sound:

- **The app's own outputs (WASAPI shared and exclusive, ASIO, DirectSound, WaveOut) play properly and no longer close the app.** VLC 3 always hands its sound over as 16-bit samples, whatever format it is asked for; they were read as 32-bit floats, twice the memory VLC gave. That made the sound wrong and ended the app a few seconds into a song, or while changing a setting. They are now read as 16-bit and turned into floating point for the volume, fades and mix.

## 2.20.2

Sound:
- **Driver settings** (*Settings › Sound › Driver settings*, desktop: Sound tab): ASIO's own settings window (buffer size, sample rate, outputs), or Windows' sound settings for the other outputs.
- **ASIO opens with any driver:** when a driver refuses a format ("Not a supported conversion"), 32-bit float and then 16-bit are tried.
- **Fewer crashes with the app's own output:** VLC's sound callbacks and the mix never let an error out (it would end the app); the sound VLC gives is always read with the channels VLC was told (a setting changed meanwhile read it wrong). Problems are noted in trace.log ("sound: ...").

## 2.20.1

- **The app's own sound output gets VLC's sound:** VLC is told the format and then its sound callbacks again (it takes the format when its output is made), so the WASAPI, DirectSound and WaveOut outputs play. trace.log notes when VLC's sound arrives (or doesn't).
- **ASIO opens:** its driver is made and run on a thread of its own (ASIO wants an STA thread).
- **VLC (DirectSound) and VLC (WaveOut)** are VLC's own outputs again (they were taken for the app's own).
- **Resampling no longer stops the player:** VLC's Speex resampler (which VLC always has) at the quality chosen; if VLC refuses the options, it starts without them.
- **Desktop lyrics editor:** editing a line (or opening the editor a second time) no longer fails: the heading's clock was still held by the heading before.
- **Thin scroll bars everywhere:** round, see-through, no arrows; wider under the mouse.

## 2.20.0

Sound (the app's own player; *Settings › Player and library › Sound*, and the desktop settings' new **Sound** tab):
- **Output drivers:** VLC's own (WASAPI, DirectSound, WaveOut), or the app's own output: **WASAPI shared**, **WASAPI exclusive**, **ASIO**, **DirectSound**, **WaveOut**. Exclusive and ASIO play each song at its own rate and let go of the device while paused (a video has sound).
- **Device:** the default one (following Windows) or any device; ASIO: the driver.
- **Bits:** 16, 24 or **32-bit** floating point. **Sample rate:** automatic or fixed (44.1–192 kHz), with **resampling** quality (SoX quick to very high).
- **Buffer** (50 ms–2 s) and **load songs into memory**.
- **Channels** (automatic, stereo, mono) and **upmix** of stereo / mono songs to quad, 5.1 or 7.1.
- **Cross-fade** (0.5–15 s), not inside an album's songs in order (optional), and on skipping (optional); otherwise gapless.
- **ReplayGain** boost, level for songs without tags, and clipping prevention.
- **Logarithmic volume** scaling.
- The visualizer listens to the app's own output directly (it works with exclusive output too).

Tags:
- **Custom tags:** tags of your own (e.g. LANGUAGE, VIBE), shown and written by the tag editor in both modes (*Settings › Tags and files › Custom tags*; desktop settings › Library).

Desktop mode:
- **The lyrics editor keeps working after editing a line:** the keys went nowhere once a line's text box closed; they go to the editor again (also after a click elsewhere in it). The ⋯ button sits further from the tabs.
- **Visualizer sliders:** opacity, height, number of bars, sensitivity and fall speed; peak marks.

All modes:
- **Taskbar preview buttons:** previous, play / pause and next under the taskbar preview (TV and desktop windows).
- **Visualizer:** sensitivity, fall speed and peak marks in the TV mode too.
- **The old YouTube plugin is gone** (music videos are built in): its folder is deleted at start and it's never loaded.

## 2.19.0

All modes:
- **Clean up genres:** the genres spelled in slightly different ways (Hip-Hop / Hip Hop / hiphop, R&B / RnB, Electronica / Electronic, plurals, typos...) found in groups and joined into one name, written into the songs' genre tags (with a backup). TV mode: *Settings › Tags and files › Clean up genres…*; desktop mode: *Tools › Clean up genres…*, which can also join any genres by hand. Works with MusicBee too.

Desktop mode:
- **Sync and edit lyrics** as in the TV mode: Now Playing's lyrics tab has a ⋯ button (or right-click the lyrics) to sync lyrics (or paste some and sync them), re-sync them, or edit synced ones line by line (times, text, inserting, deleting, shifting), and save them as .lrc, in the tag, or both.
- **Periods and works load right away:** the composers' years (their periods) and the works' details are asked for by the desktop mode too (before, only after visiting the TV mode's Classical category). The Works tab also lists the works read from the songs' titles, as the TV mode does.
- **A video's picture in the bar and Now Playing:** a poster the quick reader refuses is read the safe way; with no poster (many DVDs), a frame of the video is shown.

Mini player:
- **The floating video has its own size** (*Settings › Mini player › Look › Floating video size*): resizing the video (Ctrl + / −, the edges) no longer changes the card's size, and the other way round.

## 2.18.2

Desktop mode:
- **A Period tab** for the filter column (the "+" beside its tabs): the composers' periods (Renaissance, Baroque, Classical, Romantic, 20th century, Contemporary), in their order in time, from the composers' years.
- **The lyrics search's found lines are back** under the songs of an opened album, also under the song playing (with the line being sung under it).

## 2.18.1

YouTube:
- **The TV app plays again:** its browser waited forever to start (it was hidden while starting), so nothing played. If it still can't start in 20 seconds, the embedded player plays the video.

Desktop mode:
- **The video player's menu has the frosted glass** of the other menus (or their plain tint, with the blur off).
- **Back to the desktop mode after an album's video** also when Back leaves it playing (not only when it's stopped).
- **Switching modes during a video, both ways:** the TV mode key works in the video's full screen too, and the desktop mode key works while a video plays in the TV mode (it goes on in the Videos tab).

## 2.18.0

TV mode:
- **"Watch the music video" is outside the song's submenu** in a song's options (with the linked videos, not inside "Song").

Desktop mode:
- **The video player's menu looks like the desktop mode's menus:** small, at the bottom right over the controls, in the window's colors and fonts (no dimmed screen).
- **Back to the desktop mode after an album's video:** a video opened from an album's page, full screen, returns to the desktop mode when it ends or is closed.
- **Now Playing's picture keeps its own shape:** a wide video poster or still, an upright film poster or a square cover, whole.
- **No "Playing…" note** when you play something in the desktop mode (the bar shows it).
- **Switching modes during a video keeps the video:** the TV mode button while watching in the Videos tab shows that video full screen in the TV mode; the desktop mode button during a video in the TV mode opens the Videos tab watching it.

YouTube:
- **When the TV app can't play a video**, the embedded player plays it; when the embedded player refuses it too, the next video found plays (once), instead of going back and forth.
- **More notes in trace.log** about the YouTube players (what opened, what played, what failed), to find why a video doesn't play.

Phone remote:
- **The PC's video library on the phone** (`/api/phone/videos`, `/api/phone/play-video`): HTPC Remote 2.4 browses it and plays videos on the PC.

## 2.17.0

TV mode:
- **The track number and its dot are on the title's line** in an album's page (they sat a little off).
- **An album's videos on its page** (as in the desktop mode): after the songs, under "Videos"; Accept plays one.
- **"Not part of this album"** (a video's options, in both modes): it no longer shows with that album.
- **"Watch the music video" in a song's options** in the library too (built in, without the YouTube plugin).

Desktop mode:
- **Theater mode only while watching:** back on the list of videos (the video playing behind), the window has its colors again.
- **Now Playing during a video:** the Lyrics tab steps aside (the biography is shown).
- **The bar's picture during a video:** its poster (a cover arriving late no longer replaces it), or a still of the video when it has none.
- **The video player's own menu** (⚙ in the bar and over the picture, or `O`): chapters and renaming them, parts, audio, subtitles, the picture's shape, the speed — everything the TV mode's player has. Names are typed in a card over the picture.
- **The position bar of a video:** chapter marks, a thicker line, its knob always shown, the part played glowing.

YouTube:
- **The TV app plays the music video:** it's opened at the video's own address in the TV app (as well as the TV apps' deep link). If it still hasn't started after 15 seconds, the embedded player plays it.

All modes:
- **Octagon bokeh** (was hexagons): eight-sided, more of them, fainter. The phone's too.

Phone:
- **A video playing on the PC has its picture** on the phone (its poster, or a still of it), with its colors and background (`/api/phone/video-art`); before, the phone's background went black.

Android remote 2.3.0:
- **A video playing on the PC** shows its poster on Now Playing, and its colors and background (needs PC 2.17).
- **Octagon bokeh:** eight-sided, more of them, fainter.

## 2.16.0 (unreleased)

Mini player:
- **A click on the lyrics switches their kind:** over the cover ⇄ in its place; a right click hides them (the cover).
- **The Lyrics page centers the line sung on the window's height** (it was lower, under the song's name and the top bar).

TV mode:
- **WebView2 1.0.3719.77** (was 1.0.2592.51): the browser that the app draws itself (WebView2CompositionControl) needs a newer one.
- **YouTube at full screen from the start:** the video takes the whole screen and the bar is over it, translucent, fading away (the browser is now drawn by the app itself, so things can be over it and it fades with the rest).

Desktop mode:
- **Fades between modes:** leaving the desktop mode, its window fades out (as the TV window does for the mini player); coming into it, the TV window fades to black behind it.
- **DVD menus take the mouse** (as in the TV mode): the disc's own window is shown in the Videos tab.
- **The video's buttons are in the playback bar** while a video plays: its chapters (when it has some), −10 s, play, +10 s, stop and full screen; the shuffle, repeat and equalizer step aside. The tab's own controls (with the position bar) come at full screen, or when the bar is hidden.
- **Now Playing shows the video playing:** its title, its artist or show, its poster, and its artist's biography and pictures.
- **The video's colors:** a video playing gives the window its colors (from its poster), as a song's cover does.
- **Theater mode** (a button on the Videos tab, and Settings › Window › Videos): black around a video playing, no colors, no particles.
- **Continue or from the start:** a video stopped halfway asks (Settings › Window › Videos: ask, always continue, always from the start).
- **Fixed:** the video was blank after the TV mode's Now Playing (or going to the mini player or the desktop): the desktop window now gives the picture back as it goes.

All modes:
- **Automatic aspect ratio fixed:** the video's own display shape is kept (a 16:9 DVD, stored as 720×480, was shown squeezed at 3:2); a disc's new title takes its own shape again.

Android remote 2.2.1:
- Fixed the build (the Exit row's icon).

## 2.15.0 (unreleased)

TV mode:
- **The album's booklet from its page:** R2 (Seek forward) opens it when the album has one (the hint says so).
- **The main menu shrinks to fit** when it has more items than fit on the screen (the top one, Now Playing, was cut off).
- **The music video is built in:** the Now Playing video button and *Watch the music video* in the song's options work without the YouTube plugin (the button is turned on once).

Desktop mode, Videos:
- **By artist:** music videos, live shows and music DVDs as one poster per artist (its videos inside); a button on the tab and Settings › Window › Videos.
- **Sets:** videos joined in the TV mode (two discs of one DVD) are one poster, its videos inside.
- **DVD menus work:** a disc's menu plays in the tab's picture; the arrows and Enter choose in it, or the pad on screen (with the title menu).
- **Full screen stays in the desktop mode** (F, F11 or a double click; Esc comes back), instead of going to the TV window.
- **New controls over the picture:** a big play button, −10 s / +10 s, the position; they and the pointer fade away while it plays and the mouse rests. The title shows at the top with them.
- **The playback bar shows the video** (its title, poster and position; its buttons drive it); when the video closes, the song is back. Settings › Window › Videos can hide the bar in the Videos tab.
- **The top bar's search finds videos** in the Videos tab (the tab's own search box is gone).

Desktop mode:
- **The pointer no longer disappears** after a double click on an album (the TV window, hidden, was hiding it for the whole app).
- **Faster settings:** the frosted glass behind the cards blurs a still picture of the window, not a live one (the particles, the lines and the visualizer made it blur again at every frame), and a change redraws the window a moment after, once, so the switch slides smoothly. *Blur behind the cards* (Settings › Look) can turn the blur off: the cards then only darken what's behind.
- **The artist's pictures under the biography** (Now Playing › Biography): a click shows one large (← → the others), and its menu (right click, or the buttons) makes it the artist's photo or background, or bans it. A click on the cover no longer switches it to the artist's photo.
- **Smoother changes of mode:** the desktop window fades in and grows a little; the TV window comes in from black.

YouTube:
- **The TV app plays the music videos** (Settings › Add-ons › Video › *Play music videos in YouTube's TV app*, on by default; off: the embedded player).
- **The bar over the video fades away** after 3 seconds (the video takes the whole screen); the mouse at the top brings it back.
- **Smoother:** the video and the TV app fade in, and fade to black (the sound too) when closed.

All modes:
- **Hexagon bokeh really draws hexagons** (it fell back to the sparkles).
- **One thing plays at a time:** a video pauses the music (it used to stop it, losing where the song was), and closes the other video playing (YouTube or the video player).
- **At the start** (Settings › General; desktop: Settings › Window): the song that was playing comes back where it was, paused (as before), playing, or from its start. Where it is is now kept every 6 seconds while playing (was 15).

## 2.14.0 (unreleased)

- **What's new:** the first start after an update shows a card with what changed since the version you used before (this changelog), over the TV window or the desktop window. Scroll it with ↑ ↓ (← → a page) or the wheel, and close it with Back, Esc or *Got it*. Open it any time from Settings › Advanced › *What's new* (desktop: Settings › Window › Updates), where *Show what's new after an update* turns it off.

Android remote 2.2.0:
- **What's new:** after an update, the first start shows what changed. Settings › About has it any time, with a switch to stop it showing by itself.

## 2.13.0 (unreleased)

YouTube:
- **The right music video:** *Watch music video* now searches YouTube directly (no results page to load: faster) and scores every result instead of taking the first. The artist's own or VEVO channel, the official-artist badge, "official video" and a length close to the song's count for it. Live versions, covers, lyric videos, reactions, karaoke, remixes, sped-up edits, teasers, fancams, full albums and "Topic" channels count against it, unless the song is one of those. When none is clearly ahead, the **best 3** are shown to choose (the first plays after 12 seconds).
- **Remembered choices:** the video picked for a song, or the one switched to with L1/R1 and watched for 30 seconds, plays at once next time (Settings › Add-ons › Video, with *Forget the chosen videos*).
- **YouTube's TV app** (the consoles' and smart TVs' YouTube, youtube.com/tv) inside the player:
  - Where: the main menu (*YouTube*), Settings › Add-ons › Video, and the desktop mode's tools.
  - Controls: it's driven by the controller's own buttons, and Start closes it.
  - Account and casting: sign in with a code and cast to it from your phone.
  - Ads are taken out (optional).
- **Videos the embedded player refuses** (many labels' videos) play in the TV app instead of the desktop YouTube page; the bar's *YouTube TV app* button does it for any video.
- **Desktop mode:** *Watch the music video* in a song's right-click menu, and the song playing's music video and YouTube in the tools (⚒). They play in the TV window, and the desktop comes back when they close.


## 2.12.0 (unreleased)

Faster:
- **The library loads sooner and quicker at the start:** it starts loading as soon as the app is connected (not when a screen first asks for it), the app's own library sends it in pages of 5000 songs instead of 500 (MusicBee's plugin: 1000), and the screens waiting for it redraw their "loading" at most 4 times a second instead of after every page.
- **The TV window rests while hidden** (in the desktop mode, or in the tray): its progress bar no longer redraws every frame, and its progress, volume and lyrics stop updating until it's shown again.
- **Desktop mode:**
  - The frosted cards (the settings, the editors) no longer follow every layout of the window while closed (they did, all the time).
  - The moving lines between the panels draw 20–24 frames a second instead of 60.
  - Minimized, the window stops updating until it's restored.
  - An album opened again doesn't read its folder for a booklet again (for a minute), nor go through every video again for its videos (until the video library changes).

- **Small splash** for a start in the desktop mode (Settings › Window, on by default): a small square card in the middle of the screen with the app's icon and the library's progress, gone once the window and the library are in.

## 2.11.0 (unreleased)

Desktop mode:
- **Videos tab** (Ctrl+3): the video library to browse — its kinds as tabs (music videos, live shows, DVDs, films, shows), a search, the posters (a show is one poster that opens its episodes; a video half watched has a mark) — and a video watched right in the tab: the picture fills it, with a bar (back to the videos while it keeps playing, play/pause, −10 s / +10 s, the position, stop, full screen). Space pauses, ← → move 10 seconds, F or a double click goes full screen, Esc back to the videos.
- **Brighter playback bar** (Settings › Look): the cover's colors lighter and more saturated in the bar.
- **Particles' style** in the desktop settings (the same as the TV mode's), with a new style for both: **hexagon bokeh**, big soft six-sided shapes fading in and out in turn.

Android remote 2.1.0:
- **Exit** at the end of the settings' list closes the app; swiping its notification away (or its ✕) closes the app too.
- **A video playing on the PC** shows on Now Playing and in the notification: its title, its artist or show, "▶ Video" with its year or episode, its poster.
- **Tiny stars** stay in place and only twinkle; a new **hexagon bokeh** style.

## 2.10.0 (unreleased)

- **Booklets** (desktop mode and the TV mode): an album's booklet is its booklet folder's pictures ("Booklet", "Scans", "Encarte", "Livret", "Artwork", "Inlay"... inside the album's folder, any depth) in their natural order, and the PDFs in the album's folder or there, each page a page. The viewer shows one page at a time over everything, fitting the screen or the width (to read closely, scrolled), with its number and a strip of all the pages.
  - Desktop mode: *Booklet* under an opened album's title, or in the album's menu. ← → / Page Up/Down / the wheel turn the pages, a click on either side too; a double click or Z fits the width; T shows the pages' strip; Esc closes.
  - TV mode: *Booklet* in the album's options in the library. Left/right turn the pages, up/down fit the width and scroll, Accept shows the strip, Back closes.
- **Other pictures of the album (desktop mode):** no more small and repeated pictures. Hidden and system files (Windows Media Player's `AlbumArt_…` pictures, thumbnails) and pictures under 300 pixels are left out, and the same picture under two names shows once. They're found without slowing the album's opening.

## 2.9.0 (unreleased)

Desktop mode:
- **Review of new music, for the mouse:** Tools › *Review new music* opens a large card: the releases waiting at the left (with *Add the ready ones* and *Scan now*), the release chosen at the right with its cover now and the new one, its match, the actions (*Add to the library*, *Ready*, *Later*, a search on MusicBrainz, VGMdb or Discogs, the cover, the category, *Refuse*), its album details and its songs as text boxes (a change is sent when the box is left, or with Enter). A search shows its matches to pick from; a cover search shows the covers found.
- **More tags for several songs:** editing several songs (chosen together, or an album) reads every song's tags from its file and offers every field but the title and the number, "various" where they differ.
- **Other pictures of the album** (Settings › An opened album, on by default): the other pictures in the album's folder and its subfolders (alternative covers, back covers...), small under the cover; a click shows one large, a second click goes back to the cover. A booklet's folder ("booklet", "scans", "encarte") is left out, for the booklet viewer.
- **Fixed: moving the albums' videos took DVDs and other releases.** A video now counts as an album's only when its folders are the album's artist and title (…\Artist\Album), never a disc (DVD, Blu-ray, image) or a video linked to a song by hand. Tools › *Undo the last move of the albums' videos* moves them back. (For the move made with 2.7–2.8: Videos › the library's backups › *before-organize* › move the files back.)

## 2.8.0 (unreleased)

Desktop mode:
- **Equalizer:** the new button in the playback bar opens it: the preamp and 10 bands (60 Hz to 16 kHz) as sliders (drag, the wheel, a double click for 0), 13 built-in presets, presets of your own (*Save as preset…*, delete yours), and a preset per album: *This album* sets the playing album's own, *Switch presets by album* makes it come on by itself when the album plays, and *Albums without one* chooses what the others get (or keeps the current). The app's own player applies it (VLC's equalizer); with MusicBee the switch turns MusicBee's own equalizer on and off.
- **Several songs at once:** in an opened album, Ctrl+click and Shift+click choose songs; a right click on them plays them, queues them, or edits their tags together (their artist and the fields they share; "various" where they differ).
- **Open the file's folder** in the albums' and the songs' menus (Explorer, the file chosen).

## 2.7.1 (unreleased)

Desktop mode:
- **Hearts of loved songs** (Settings › An opened album, on by default): a loved song's heart stays shown in an opened album; the stars and the other hearts show under the mouse.
- **Lyrics in the playback bar** (Settings › Now playing): the line being sung at the right of the song, above the position bar.
- **Fixed:** the glow of the song playing looked like a dark smudge on light cards (it's off on them now).
- **Fixed:** 2.7.0 didn't build (a missing namespace).

## 2.7.0 (unreleased)

Desktop mode:
- **Albums' videos:** an opened album lists its videos after its songs (with their numbers, from the files' names), and a double click plays one. They are found in the album's folder, linked to its songs in the video library, or in the video library under the album's artist in a folder named after the album (where *Organize the files* put them).
- **Videos stay with their albums:** *Organize the files* (the video library) now leaves a video where it is when its folder has music in it (an album's own videos).
- **Moving them home:** Tools › *Move N album videos into their albums' folders* moves the albums' videos kept elsewhere into their albums' folders, with the video library's backup to undo it. The music folders become video-library folders too (music videos), so the videos stay listed.
- **F5 looks for new music** (customizable in Settings › Keys), and the scan shows what it finds as it goes: the library reloads every few seconds while new albums come in.
- **Readable on bright cards:** the songs' lengths, the other artists under a title, the ratings and hearts are see-through black on a light card and see-through white on a dark one.
- **The arrow** no longer shows a line under it: it's drawn over the card, its foot covering the card's top line.

## 2.6.2 (unreleased)

Desktop mode:
- **Opened album colors, as MusicBee's:** the card is the cover's main color as it is (mostly how much of the cover it covers): a yellow cover gives a yellow card, a pink one a pink card, a dark one a dark card, a little darker toward the bottom right. Its text is dark on a light card and light on a dark one. The "artist · year" line is in the cover's most vivid color, darkened or lightened to stay readable.
- **The arrow** over the opened album is in the card's color where it points, with the card's thin outline on its two sides, opening into the card.
- **Opened album:** the songs a little closer together, more room at the bottom.
- **Fixed:** the cover's reflection still ended in a hard edge (its fade was measured on the whole cover, not the room it has).
- **Fixed:** changing what shows under the covers (the year, the type) needed a restart.

## 2.6.1 (unreleased)

Desktop mode:
- **Typing letters** in the library now opens the first album of the first artist whose name starts with them (the new default; *An artist* and *An album* stay in Settings › Library).
- **Opened album:** a very thin outline. The cover's reflection always fades out fully, even when the songs leave little room (no hard edge). *Clearer song numbers* (Settings › An opened album) makes the numbers brighter and bolder.
- **Under the covers:** the release type is a line of its own between the title and "artist · year".

## 2.6.0 (unreleased)

Desktop mode:
- **Tag editor:** right-click an album (*Edit the album's tags*) or a song (*Edit tags*), or use the new tools button for the song playing. A frosted card with every field as a text box: a song's tags read from the file, or an album's shared fields ("various" where its songs differ). Changed fields are marked in the accent. *Save* (Ctrl+S), *Find a cover* (the covers found in a row, the one now first; click one to apply it), *Undo the last change* and *Revert*. Esc or the ✕ asks first when there are unsaved changes. The same writing as the TV mode's editor, with its backups.
- **Tools button:** edit the song playing's tags; with the app's own library, *Look for new music*, *Check the new-music folder* and *Review new music* (the review opens in the TV mode for now).
- **Colors, as MusicBee's:** the opened album is a dark, muted tint of the cover's main color, a little lighter at the top left; its "artist · year" line is in the cover's most vivid color, light. The playback bar follows the same muted tone.
- **Typing letters** can jump to an artist or to an album (opened): *Typing letters jumps to* in Settings › Library.

## 2.5.3 (unreleased)

Desktop mode:
- **Opened album:** one color, as Eole's: the cover's main color, rich but not bright, a little lighter at the top left and darker at the bottom right (no pattern). The playback bar takes a deep version of the same color.
- **Lines between the panels:** fainter still in the dark looks.
- **Settings:** a thinner scroll bar.
- **Fixed:** typing letters went into the search when it still had the keyboard. A click outside the search now takes the typing away from it (and closes it when empty), so letters jump to the artists.

## 2.5.2 (unreleased)

Desktop mode:
- **Colors, as Eole's:** the opened album is in the cover's main color, deep and calm (not light and bright), and the colors are picked closer to what covers most of the picture. The playback bar is in the cover's colors, bold and opaque. In the light look both stay deep, with light text (*Deep colors in the light look*, Settings › Look, turns that off).
- **Lines between the panels:** fainter in the dark looks.
- **Other artists** under a song's title are fainter.
- **Typing letters** in the library jumps to the artist whose name starts with them ("c", "a": Carly Rae Jepsen).
- **Keys:** a new *Keys* tab in the settings. The search's shortcut, a shortcut to switch the search between music and lyrics while typing (Ctrl+L), and the shortcuts to the modes can be changed there or in the TV mode's Settings › Controls.
- **Mode shortcuts:** new actions *Desktop mode* (F12, as before, now customizable) and *TV mode* (no key at first), and *Mini player* works from the desktop mode too.

## 2.5.1 (unreleased)

Desktop mode, more changes:
- **Opened album:** touches the library's edges, fully opaque, in a pattern of the cover's colors (a sweep with two soft pools of light), with the arrow above it in the card's color. The title is smaller. A reflection of the cover fades out below it when there's room (can be turned off). A song by another artist than the album's shows that artist under its title. The song playing shows the line being sung under it (synced lyrics; can be turned off). The lyrics search no longer shows the found lines. The album's rating stays visible once rated.
- **Covers:** covers that aren't square show whole (the rest see-through), in the wall, the opened album and the playback bar. *High-resolution covers* makes the wall sharper.
- **Colors:** a new way of picking a cover's colors: the most present clear colors, kept bold instead of averaged into a muddy overall tone.
- **Playback bar:** lower, in the cover's colors in every look (can be turned off). The cover fills its height with square corners. The buttons sit beside it: previous, play/pause, next, **stop**, then shuffle and repeat. The song (title · artist) sits above the position bar. The rating stars are gone. The volume is a button: its bar slides out under the mouse (a click mutes, the wheel changes it).
- **Lines between the panels:** faint lines between the top bar, the filter column, the albums, the side panel and the playback bar, moving as the app's selection motion (can be turned off).
- **Filter column:** a **Works** tab (in Classical from the start; any category through **+**).
- **Settings:** the heading just says *Settings*.
- **Mini player:** *"Desktop mode" in the menu* (Settings › Mini player › Behavior, and in the desktop mode's Window tab) hides its entry.

## 2.5.0 (unreleased)

Desktop mode, the second round of changes (and Android remote 2.0.0):
- **Opened album:** more compact, like the cover is tall, with no Play button (double-click a song to play from it). The album's rating sits at the right, under the songs' count and length. The type (Game, Movie, EP...) can follow the year: "Artist · 2004 · Album". Romanized and translated names are fainter. A new option removes the dot between a song's number and its title. The card's colors now blend from the last album opened into the new one.
- **Look, mix and match:** the dark, light and app looks can each be mixed with the song's cover blurred behind everything and with the cover's colors (a soft gradient over the look). Both are also in the look button's menu. A new song's cover and colors fade in slowly instead of switching at once.
- **Corners:** square, soft or round, for the covers, cards, menus and buttons.
- **Particles:** the theme's sparkles (bokeh, stars, dust) float behind the desktop window too, as in the TV mode and the mini player. They can be turned off.
- **Visualizer:** the music's spectrum along the foot of the window or behind everything, with its shape, colors, strength and height.
- **Settings:** in tabs (Look, Library, An opened album, Filter column, Now playing, Visualizer, Side panel, Window), on a frosted card that blurs and darkens only what is behind it. Their scroll bar is the desktop mode's thin bar, and the switches and choices are round.
- **Menus:** the right-click menus are frosted cards too; the rest of the window is no longer blurred and darkened. *Only (artist)* is gone from the albums' menu.
- **Now playing:** only the year shows after the album, never the full date. The lines not being sung are fainter. The line sung can be white instead of the accent, and can glow.
- **Filter column:** each category (Modern, Classical, Soundtracks) has its own tabs.
- **Lyrics search:** the search field has a switch to look in the songs' lyrics instead of their names (with the app's own library, not MusicBee's). The albums with matching songs are shown, and an opened album shows the line under each matching song.
- **Android remote 2.0.0:** the mark of the song playing and the tabs' underline move as in the TV mode: pulse, wave or sweep (Settings › Look › Highlight motion).

## 2.4.0 (unreleased)

Desktop mode, the first round of changes:
- **Fixed:** maximized, the window went under the taskbar and showed a thin white line at the top. It now fills the screen's work area.
- **Fixed:** a song moved in the queue stayed marked.
- **Album wall:** no play button or sound mark over the covers. The album playing has its title in the accent instead. A cover lightens a little under the mouse. Opening an album unfolds it, with the rows below sliding down, and closing folds it away.
- **Opened album:**
  - A card in the cover's colors (toned to the dark or light look), with only a Play button (no card behind it).
  - The songs' count and length sit at the right edge, fainter, with the type (game, movie, EP...) under them when asked.
  - The album's rating appears under the mouse; click a star to rate it, or its left half for half a star.
  - Each song shows its heart and stars under the mouse, to love and rate it.
  - Romanized or translated names show below the titles or after them (smaller, fainter).
  - The cover can be at the left or the right.
- **Filter column:**
  - Pictures beside the names: the artist's photo, a franchise's own picture, or else a cover. They can be circles or squircles, small, medium or large, and turned off.
  - Counts are off by default.
  - The Genres tab is gone. A **+** adds tabs listing any tag: genre, year, decade, album artist, composer, conductor, orchestra, release type, media type, soundtrack type, the game, film or series, franchise. Right-click a tab to remove it.
- **Now playing:** the song's title, artist and album sit under the cover. Click the cover to see the artist's photo in its place, and click again for the cover. There's an *Only three lines* option for the lyrics.
- **Queue:** each song's second line is "Artist · Album", fainter. A heart appears under the mouse to love the song.
- **Playback bar:** the play/pause button has no circle behind it.
- **Search:** a button among the others at the top right. It opens into a field without a card, and closes back when emptied.
- **Side panel:** shown or hidden separately with the library and with Now playing.
- **Menus:** while a right-click menu is open, the window behind is blurred and darkened.
- **Lists:** every list's top and bottom fade out (the top only once scrolled). Views and the side panel come in with a short fade and slide.
- **Look:** tabs in capitals, the chosen view on a card or underlined, a glow on what is chosen or playing, and the app's selection motion (pulse, wave, sweep) on chosen rows.
- **New settings** in the desktop window's settings for all of the above, plus album spacing, year and type under the covers, and *No splash screen*. With *No splash screen*, when the app opens in the desktop mode it goes straight to it, without the TV window's splash.
- **Command line:** `--desktop-view=library|nowplaying`, `--desktop-search="text"`, `--desktop-look=app|dark|light`, `--desktop-queue=on|off|toggle`.
- **Mini player:** on its Lyrics page, Enter (A) or a right click switches *only three lines* on and off.

## 2.3.0 (unreleased)

- **Desktop mode: playlists.** The side panel has two tabs, *Queue* and *Playlists*. Playlists lists the player's playlists. Click one to see its songs, with play, shuffle and back buttons. Double-click a song to play the playlist from it. Right-click a song for play from here, play next or add to the queue, or right-click a playlist to play it. The list follows changes made in the player.
- **Desktop mode: settings** (the ☰ sliders button in the top bar). Each setting has its help text, and a change applies at once:
  - **Look:** the look, and whether the song's cover shows blurred behind the window (the app's look).
  - **Library:** cover size (small, medium, large); what a click on a cover does (opens it, a double click plays it; or the other way round); whether the album playing is marked.
  - **Now playing:** lyrics size, and italic lyrics.
  - **Window:** open at startup (if it was the last mode used, always, never); what the close button does (as the TV window, end the app, to the tray).

## 2.2.0 (unreleased)

- **Desktop mode: Now playing.** A second view (the tabs at the top left, or `Ctrl+1` / `Ctrl+2`): the cover large, the song's title, artist and album · year, then two tabs. *Lyrics* shows the synced lyrics, gliding to each line, with the one sung in the accent. *Biography* shows the artist's photo and biography. Click the artist to see their albums in the library, or the album to open it there.
- **Desktop mode: the queue** at the right (the queue button in the top bar, or `Ctrl+Q`). The song playing is marked and kept in view. Double-click a song to play it. Right-click for *Play now*, *Play next* and *Remove*. Drag a song up or down to move it. The panel's width can be dragged.
- **A frozen app leaves a note:** a watcher on the side notices when the screen stops answering for 15 s. It writes the time, the app's last steps and its memory, threads and handles to `crash.log`, and another line when the screen answers again. `trace.log` gets the same numbers every 30 minutes, so a slow leak shows up over hours.
- Desktop mode: the blurred cover behind the window no longer keeps an extra copy in video memory, and the lists' smooth scrolling stops while the window is hidden.

## 2.1.0 (unreleased)

- **Desktop mode:** a normal window made for the mouse, in the style of foobar2000's Eole theme, as a third mode next to the TV mode and the mini player. Open it with `F12`, the tray menu, the mini player's menu or `--desktop`. It opens by itself next time if the app was closed in it. See [docs/desktop-mode.md](docs/desktop-mode.md).
  - **Library:** a filter column (artists, composers or franchises, or genres, with album counts) and a wall of covers. A click opens an album in place under its row: cover, details, buttons and songs ("1 ⋅ Title … ♥ 3:45", two columns when long). A double click plays it. Right-click menus on albums, songs and filter entries. Sorting by artist, title, year, type or songs; Albums / Works in Classical; search across albums and songs.
  - **Playback bar:** the song (a click opens its album), shuffle, previous, play/pause, next, repeat, a draggable position bar, love, half-star rating, mute and a volume bar.
  - **Looks:** the app's theme (over the song's cover, blurred), dark or light.
  - Window: drag the top bar, double-click to maximize, resize from the edges. Size, place and the filter column's width are remembered.
  - Keys: Space, Ctrl+←/→, Ctrl+↑/↓, Ctrl+F, Esc, F12.

## 2.0.38 (unreleased)

- **Mini player's Lyrics page: only three lines** (Settings › Mini player › Now playing › *Lyrics page: only three lines*): the line before, the one sung and the next; the list still slides smoothly to each new line. Without it, the lines fade out at the page's top and bottom.
- **Less memory:** the covers kept in memory are limited to the 700 used last (before, every cover seen stayed until the library was read again: hundreds of MB in a large library). A cover on screen keeps its own picture; one scrolled away long ago is read again from the disk cache. The pictures read from files (franchises, soundtracks) keep at most 200.

## 2.0.37 (unreleased)

- **Mini player's lyrics scroll smoothly** (Now Playing and the Lyrics page). The list was cut at the view's height before it moved, so lines further down came up blank, and the position of the line sung was measured before it turned semibold (and maybe wrapped), so the list jumped or stopped off-center.
- **"Not part of a franchise" in the mini player and on the phone:** a title marked so is no longer listed in the mini player's Franchises tab (as in the library). The songs sent to the phone carry `standalone: true`, so the phone leaves them out of its Franchises too.

## 2.0.36 (unreleased)

- **Mini player: Lyrics page.** *Menu › Lyrics* opens the lyrics on a page of their own, as on the phone: the song at the top, the lines large, the one sung in the accent and in the middle, the others fading away from it and at the page's edges.
- **Franchises with their own pictures:** in the mini player's Franchises tab (and the library's franchise lists), a franchise shows its own picture (the `franchise-*` or `soundtrack-*` files beside its songs) instead of an album cover, when it has one. The cover shows until it loads.
- **Phone remote:** `/api/phone/backdrop?url=&icon=1` gives the picture meant for a franchise's small square (its own `franchise-*` first, not a wide background).

## 2.0.35 (unreleased)

- **Franchises without visiting the library first:** at startup the player reads what it already knows about each soundtrack (no online lookups), so the mini player and the phone group soundtracks by franchise straight away. Before, they only did after the library's Soundtracks › Franchises page had been opened once.
- **Song lengths in the mini player's library:** the library's songs now carry their length, so the mini player's lists (and the phone's) show it at the right, beside the ♥.
- **Phone remote:**
  - `POST /api/phone/queue-clear?upcoming=true` clears the songs after the one playing; without `upcoming`, the whole queue.
  - `/api/prev?direct=true` goes straight to the previous song, even when the song playing is past its first seconds.

## 2.0.34 (unreleased)

- **Franchises found from what the library knows:** a soundtrack with no franchise of its own gets one when another album for the same game, show or film has one, or when its title starts with a franchise's name ("Halo 3: ODST" → Halo). This is shown only, not written to the files. Albums marked *Not a franchise* stay on their own.
- **Soundtracks in the artist background:** with *Background: artist photos*, a soundtrack playing rotates its game's, show's or franchise's pictures (the ones kept beside the songs) instead of the composer's photos.
- **Composer and franchise from Now Playing:** the jump menu (A on the bio) also offers *Composer: …* for classical and *Franchise: …* for soundtracks.
- **Mini player:** Classical's *Works* tab shows names only, without covers.
- **Phone remote:** `/api/phone/backdrop?url=` gives a soundtrack's picture, for the phone's background.

## 2.0.33 (unreleased)

- **Franchises without a franchise:** a soundtrack with no franchise and nothing saying what it is for is listed under its album's name in Franchises. Before, it was listed under its album artist, so an artist's name showed among the franchises.
- **Phone remote:**
  - The songs sent to the phone carry their franchise, what they are for and their work, as the library shows them, whatever category the PC shows.
  - Lyrics found or downloaded for the song playing reach the phone at once (a `lyrics` event).

## 2.0.32 (unreleased)

- **Mini player's library tabs by category:** Classical shows *Composers · Albums · Works*. Its Albums tab now lists the real albums, and the works got the third tab instead of Tracks. Soundtracks' first tab is named *Franchises* (it was *Album artists*, though it listed franchises).
- **Phone remote:**
  - The library loads faster on the phone. Big answers go compressed (gzip) when the phone takes them, about ten times smaller.
  - The phone also reads the songs in larger pages, and doesn't read them again when the library hasn't changed since last time (`session` in `/api/phone/info`).

## 2.0.31 (unreleased)

- **Phone remote:** more for the Android app (1.1.0).
  - The phone gets the PC's theme colors and the mini player's background (cover, colors, artist, none, and how dark), so it can look the same.
  - Songs can be moved in the queue (drag and drop on the phone) and taken out of it.
  - Each download file comes with its category's folder (the music folder, or where the category's music is organized) and the category. The phone can then give that folder a name of its own, for example "Música/Clássica" → "Classical".

## 2.0.30 (unreleased)

- **Phone remote, the computer's side** (*Player and library › Sharing and control › Phone remote*): what the Android remote app will use. It is off by default. The Android app itself comes separately.
  - **Pairing:** *Pair a phone…* shows a 6-digit code for 5 minutes, plus this computer's address. The phone types the code once and gets its own key. Only a hash of each key is kept here.
    - *Paired phones* lists each phone with when it was last seen. Forgetting a phone cuts it off at once.
    - After 5 wrong codes, pairing is cancelled.
  - **Finding the computer:** the phone finds it by itself on the home network (UDP 8978). The address can also be typed in.
  - **What the phone can do:**
    - play, pause, skip, seek, set the volume, shuffle, repeat, favorite and rate;
    - live state as it changes;
    - browse the whole library (every category, with composers, works, franchises and what each soundtrack is for);
    - covers and artist photos, made small (kept in `PhoneArt`);
    - any song's lyrics, synced or plain;
    - *Search lyrics*;
    - the queue (jump to a song, add songs now, next, last or shuffled) and the playlists.
  - **Downloads to the phone:** the phone asks for a list of files for the songs it chose. Each file comes with its place on the phone: the music folder's name, then the same folders as here.
    - The songs' own `.lrc` or `.txt` come along, plus the pictures and details in their folders (and the artist folder's pictures).
    - Files are sent as they are and can resume where a download stopped.
    - Only library songs and the files beside them can be read.
  - Port 8977 by default. Windows may ask once to allow the app on private networks.
- **Control API:** files can be streamed with Range (for the phone's downloads). A server can now listen on the home network with its own keys; the control API for other apps still listens on this computer only.

## 2.0.29 (unreleased)

- **Search lyrics finds the words together:** "my gun" lists the songs whose lyrics have *my gun* (also across a line break). Only when none has it are the songs with both words anywhere listed. The line shown is the one with the words together, else the one with most of them (it used to show the first word's line, often a plain "my…").
- **Autofill on the search keyboard** (main library and mini player): suggestions above the keys. ↑ from the top row reaches them, ← → choose, A takes one, or click one.
  - Searching music, they are the library's names (artists, albums, songs, composers), and one replaces what is typed.
  - Searching lyrics, they are the lyrics' words that start like the last word typed, the most used first, and one finishes that word.
  - Switching with RT changes them too.
- **The app opens searching music:** *Search lyrics* lasts only while the app is open. It used to be remembered, so the library looked like it was still searching after reopening.

## 2.0.28 (unreleased)

- **Search lyrics works:** its answer used the same message name as the lyrics download's, so the app opened the "Lyrics for …" download menu (a list of "plain text"), and the search found nothing and kept saying it was reading. The songs whose lyrics have the words are now listed like any search (tracks, and the albums and artists that have them).

## 2.0.27 (unreleased)

- **Search lyrics ↔ Search music:** the library's search (and the mini player's) can look in the songs' own lyrics.
  - **How to switch:** in the search box, a button beside the title switches it (also RT, or Tab on the keyboard), and its label and the box's title follow. The search bar at the top right shows *Music* or *♪ Lyrics*; a click switches it.
  - **What is read:** the `.lrc` or `.txt` beside the song and the lyrics in its tags, synced or plain.
  - **Results:** the artists and albums tabs list the ones with such songs, and the line under the tabs shows the chosen song's line with the words.
  - **Speed:** the first search reads every song's lyrics (it shows how far). After that, only songs whose file or lyrics changed are read again (`library/lyrics-index.json`).
  - The choice is remembered and shared by the main library and the mini player. The settings' search never looks in lyrics. Not available in the MusicBee mode.

## 2.0.26 (unreleased)

- **Selection motion** (*Appearance › Lists › Selection motion*): the selection marks move.
  - *Pulse* glows up and down.
  - *Wave* brightens the outline's parts one after another.
  - *Sweep* sends a light round the outline and turns the glow around.
  - It moves outlines, underlines, bars, fills and glow, and the outlines of chosen cards, tiles and covers (library, home screen, picture gallery, review).
  - The selected items share a few animated brushes, so long lists cost nothing more.
- **The mini player's library shows the albums again in Modern and Classical:** it used whatever the main library's last tab listed (a soundtrack tab's games, the classical performers), so a category could look empty. It lists the category's own artists and albums now.
- **The mini player has particles:** the theme's sparkles, bokeh, stars or dust, fewer and smaller for the card (mini player settings › Window › *Particles*). They rest while it is hidden.
- **The mini player's category colors can be turned off:** *Names in their category's color* is in its settings too (Look). Off, the categories use the theme's text and accent.
- **B / Circle on an album opened from the home screen** (X / Square on the picks or favorites) goes back to the home screen. The library stays as it was.

## 2.0.25 (unreleased)

- **Franchises as shelves:** a new view for the Franchises tab (view options › *View* › *Shelves*), like the mockup. Each row has what the franchise is (GAMES · MOVIES · ANIME), its name, since when, and its titles and albums on the left, with all its albums beside it. ← → choose an album (A opens it). ← past the first album chooses the name (A or a click opens the franchise). The chosen row's franchise background shows behind the list.
- **"Not part of a franchise" leaves the Franchises tab:** those titles stay only in Games, Movies, Shows & anime.
- **The artist gallery has the pictures the background shows:**
  - It shows the pictures kept for the rotating background, and the photo and background you chose, first.
  - It searches the artist's name and its romanized or translated form.
  - It leaves out Deezer's look-alikes with another name and shows each picture once.
  - It is searched online again after a week (it used to keep its first result forever).
- **X / Square on an album in the Hub or Top shelf** (today's picks, favorites) opens its page in the library, in its category. A still plays it.
- **Names in their category's color** (*Appearance › Library*): off, the lines under names (a franchise's kind, a composer's years, the home screen's albums) use the theme's colors. The category tabs and the chosen tab keep their color.
- **Search in the list** (*Appearance › Settings*): off, *Search* is no longer the first category. It appears only while something is searched (button, Ctrl+F, F7, left stick's click).

## 2.0.24 (unreleased)

- **"First album's cover" works in the Games tab:** an album without a cover of its own used to get the game's art kept beside its songs (`soundtrack-cover.jpg`, the biggest picture in the folder), so it looked as if the setting did nothing. Those pictures are never an album's cover now; the covers kept from before are dropped once, so they come again as they should.
- **Find the right game, movie, show, anime or franchise:** like the Media Center's *Fix the match*. Search its name, the name taken from the album, or other words; *Look among* games, movies, shows or anime. Every site of that kind that is set up is searched (IGDB, RAWG, Steam, LaunchBox, TMDB, TVmaze, AniList and the others, plus Wikipedia). The results show their year and site, and a line under the list says more about the one chosen (platforms, what it is about). The one you pick brings its details and pictures, kept as changed by hand. A franchise is searched on Wikipedia, IGDB (franchises and series) and TMDB (collections). *Let it pick the closest by itself* is the old automatic search.
- **Not part of a franchise:** in *Edit details…*, a title can stand on its own. Its FRANCHISE tag is ignored, and no lookup gives it one again, also when looked up again. A franchise's options have *Not a franchise…*, which splits it into its titles. It is kept in `soundtrack.json` too (`for.standalone`).
- **The soundtrack menus, clearer:**
  - An album's or a title's options: *It's a*, *Find the right game…*, *Edit details…*, *Change pictures…*.
  - A franchise's: *Find the right franchise…*, *Edit details…*, *Change franchise pictures…*, *Not a franchise…*.
  - *Change pictures…*: *Pick a cover…*, *Pick a background…*, *Download both again from…* (the sites, in a menu of their own), *Search with another name*, *Sites for … and their order…*.
  - *Soundtrack details…* is now *Edit details…* (without the pictures, which have their own menu), and *Write into the tags too…* is *Write the details into the tags…*.
- **The mini player's library has the categories:** Modern · Classical · Soundtracks above its tabs (when there is more than one), the one shown in its color. Click one or use LT/RT (unless *Library triggers* jumps through letters). The main library follows: it opens on the category chosen there, at its own tab.
- Menus can show a line about the item chosen under the list (used by the search results).

## 2.0.23 (unreleased)

- **Downloaded soundtrack pictures show again:** many sites (SteamGridDB, RAWG, AniList and others) send WebP or AVIF pictures. The gallery could show them, but the library's tiles, pages and backgrounds couldn't, so a picture you chose or downloaded showed nowhere.
  - Pictures are now saved as JPEG (PNG when they have transparency), whatever the site sent. Something that isn't a picture (an error page) is no longer saved as one.
  - Pictures already downloaded in those formats are read the safe way, so they show without downloading them again.
  - A new pick replaces the old file even when its type differs (`soundtrack-cover.webp` → `.jpg`), in the art folder and beside the songs.

## 2.0.22 (unreleased)

- **Library backups** (*Settings › Player and library › Backups*):
  - **What's in one:** the songs with their plays, ratings, favorites and dates, the playlists, the album and artist favorites, the soundtrack and classical details, the review, the queue and the settings. *Pictures too* adds the artists' pictures, the kept covers and the soundtrack art. The music files aren't touched.
  - **When:** *Back up now*, every day or every week by itself (every day at first), and before importing MusicBee's or another player's library. The newest automatic ones are kept (10 at first); the ones made by hand stay.
  - **Restore:** *Restore a backup…* lists them with their songs and size. You can restore only the library or the library and the settings. What's there now is backed up first, then the app opens again and puts the backup back before reading anything.
  - **Where:** `LibraryBackups` in the app's folder, or a folder you choose (another drive is safer).
- **A search button in the settings:** at the top right, in every settings style, like the library's: a bar showing what's searched (✕ clears it), or only the magnifier. Ctrl+F, F7 and the left stick's click search too. *Appearance › Search button* chooses bar, icon or off.
- **Changes show up without restarting:** a change made while the library was still loading (a folder's category, a song's category) was lost until the app opened again. Now the library loads again once it finishes.

## 2.0.21 (unreleased)

- **Changing what a soundtrack is (Game, Movie, TV, Anime) works:** the old kind no longer comes back. A kind, title or franchise changed by hand before used to be put back the moment the lists were redrawn, before the new one was saved. With *Keep details in: the song tags*, the change now goes into the tags and the kept details both, so an earlier change can't win over it. *Soundtrack details…* shows the kind in your language.
- **Back goes to the menu you came from:** from *Soundtrack details…*, *Pictures…*, the picture gallery (B) and its options, *Search again…*, *Write the details into the tags*, *Category…*, *Look up on VGMdb or Discogs…*, *The work's details…* and *Add to a playlist…*, Back opens the options group they were in (the album's, the title's, the franchise's, Tags or Playlists), not the first list. After you type a detail (or cancel), *Soundtrack details…* comes back on the same row.
- **Songs keep their category:**
  - When organizing moves a song whose category comes from its folder to a place of another category (for example, a soundtrack going under the usual root because Soundtracks has no folder of its own), its category is written in its `CATEGORY` tag, so it doesn't become Modern.
  - The review writes the `CATEGORY` tag only when you chose the release's category there. Otherwise the folder decides, as it is set when the release is applied. A release found before its folder got a category used to be written as Modern.
  - A category's root folder never makes a place Modern.
  - The folders' categories are found whatever the letter case, and the log lists them when the app opens and when one changes (to find out what happened if they change again).

## 2.0.20 (unreleased)

- **Import from Jellyfin / Emby and Plex:** your plays, favorites, ratings, last played, date added and playlists, from your server (its address and a key). A song whose path isn't on this computer is matched by artist, title and album. That also helps iTunes, MediaMonkey and Clementine libraries copied from another computer.
- **Franchise pictures from every site:** besides IGDB's franchises, TMDB's collections, SteamGridDB and Wikipedia, the franchise's name is looked up on every game, movie, show and anime site: LaunchBox, ScreenScraper, RAWG, Steam, GameTDB, Fanart.tv, TheTVDB, OMDb, TVmaze, AniList, MyAnimeList, iTunes and IMDb. Their order and on/off are in *Soundtrack sources › Franchises…*.
- **Original aspect ratio** (was "Its own shape"): the selection's frame now follows the picture's own edges.
- **Classical's own picture shape:** the composers' and performers' view options have *Picture shape* (circle, squircle, rounded, or as everywhere).
- **Descriptions** no longer end with where they came from ("— Wikipedia").
- **Settings:**
  - *Show where you are* turns the "Settings › Appearance › Library" title off.
  - Rail and cards: clicking another category no longer keeps showing the previous one's tab, and a page with a single card uses the whole width.
  - Tiles: they share the whole width of the screen, and the top and bottom edges fade.
- **Home (Hub, Top shelf):**
  - The shelves fill in as soon as the home screen opens; before, they only showed after the Library had been opened.
  - The rows fade at the left and right edges, and the screen at the top and bottom, where something is hidden.

## 2.0.19 (unreleased)

- **Import from other players** (*Settings › Player and library*):
  - **Sources:** iTunes / Apple Music, MediaMonkey 4 and 5, Clementine, Strawberry and Kodi. For foobar2000, Winamp, AIMP, VLC or any other player, use a folder of playlist files (.m3u, .m3u8, .pls, .xspf).
  - **What comes in:** ratings, loved songs, play and skip counts, last played, date added and the playlists, matched by file.
  - **Again later:** importing again brings only what changed there since. Each player's library is found by itself, or you choose its file.
- **The new home screens scroll with the choice and fit any window:**
  - The hub's tiles and album rows, and the top shelf's menu, categories and picks, scroll sideways to show what is chosen.
  - The whole screen scrolls up and down, and the mouse wheel scrolls it too. The album rows now hold more albums (16 on the hub, 20 on the top shelf).
- **The new settings styles fit too:**
  - The tiles follow the window's width (D-pad up and down move by as many as fit across).
  - The cards' tabs scroll to the chosen one.
  - The live preview scrolls when the window is small.
- Franchise and composer cards with no name say "No franchise" / "Unknown composer", not "Unknown artist".

## 2.0.18 (unreleased)

- **Two new home screens:** *Settings › Appearance › Main Menu › Home style* switches between:
  - **List**: the menu you know.
  - **Hub**: big tiles over album shelves. Now Playing's tile shows the cover and progress. The shelves are today's picks and your favorites (or the best rated), and A plays an album. New music waiting in the review gets a line.
  - **Top shelf**: the menu across the top (← → or LB / RB), with a shelf under it showing what the item holds. Now Playing shows its big card, and the Library shows its categories with their covers and counts, opening on the one you choose.
- **Four settings styles:** *Settings › Appearance › Settings style*:
  - **List**: two columns.
  - **Tiles**: a grid of the categories, each with its icon and what is inside.
  - **Live preview**: one list, with a preview on the right that redraws as you change things. It shows the categories with the highlight and capitals chosen, list rows with the selection mark, and Now Playing's line in the title font and accent, plus what the setting does.
  - **Rail and cards**: an icon rail, the rows in cards by section with their explanations under them, switches for on/off, and the submenus as tabs (LB / RB).

  The title shows where you are (Settings › Appearance › Library) in the new styles. They all have the same settings, the search included.

## 2.0.17 (unreleased)

- **More game sources:**
  - **RAWG** (free key): names, years, developers, descriptions and backgrounds.
  - **ScreenScraper** (developer credentials, and your account if you like): retro and console games' boxes, fanart and screenshots.
  - **The LaunchBox Games Database**: it has no API, so its whole database is downloaded once from the settings (in the background, with its progress) and searched on your computer. It gives box fronts, fanart backgrounds and screenshots.
  - **GameTDB**: covers of Wii, GameCube, Wii U, Switch, 3DS, DS and PS3 games, found by their title lists (small, downloaded the first time).
  - IGN isn't one of them: it has no public API, and it isn't scraped.
- **Media Center's sources for movies, shows and anime:** TheTVDB, Fanart.tv, OMDb, iTunes, IMDb and MyAnimeList (through Jikan) join TMDB, TVmaze and AniList. TV shows can be found on TMDB and TheTVDB too. The keys are shared with Media Center.
- **Choose the picture yourself:** *Pictures… › Choose a cover… / Choose a background…* shows every picture the sources have in a gallery, like the artists' pictures. Covers are shown whole, in tall boxes. The options button searches other words, switches between cover and background, or opens the sources. It works for franchises too.
- **Your order, your sources:** *Tags and files › Soundtrack sources* lists the sites for games, movies, TV shows, anime and franchises. Turn each one on or off and move it up or down. The automatic lookup follows that order: the first site that knows the title says what it is, and a site higher up gives the pictures. The keys are there too, grouped as *Game sites* and *Movie and show sites*.

## 2.0.16 (unreleased)

- **Pick a picture source:** *Pictures…* (album and title options, and in *Soundtrack details…*) downloads the cover and background again from the source you choose. It lists the ones that fit, best first:
  - Games: IGDB, SteamGridDB, Steam, Wikipedia.
  - Movies: TMDB, Wikipedia.
  - TV: TMDB, TVmaze, Wikipedia.
  - Anime: AniList, TMDB, Wikipedia.

  *Search for* changes the name looked up. Every album of that title gets the new pictures, in their folders too.
- **Franchise pictures…** replaces *Choose franchise picture* and *background*, which searched music sites for a musician. It uses IGDB (the art of the franchise's best-known game), TMDB's collections or Wikipedia. Movie franchises try TMDB first.
- A source that needs a key says so (in the menu, and in a toast that says where to type it). A source that finds nothing says so too.
- IGDB franchises are matched more loosely ("Final Fantasy" also finds "Final Fantasy Series"), and TV shows can now come from TMDB.
- A picture downloaded again shows at once (it used to keep showing the old one until a restart).

## 2.0.15 (unreleased)

- **Soundtrack details live beside the music, not in the tags:** each soundtrack album's folder gets a `soundtrack.json` with its art beside it (`soundtrack-cover.jpg`, `soundtrack-background.jpg`, `franchise-cover.jpg`, `franchise-background.jpg`). The file holds the game, movie or show, its kind, year, studio, description and franchise.
  - The player reads it back before looking anything up, so another computer or a reinstall finds everything at once.
  - Other programs can read or import it. [Soundtrack files](docs/soundtrack-files.md) has the format and examples in Python, PowerShell and C#.
  - *Keep details in* (*Tags and files › Categories › Soundtracks*) chooses: album folders (the default), this app only, or the song tags (what *Write what is found into the tags* did before).
  - *Soundtrack details…* and *It's a…* now change the details where they are kept, without touching the tags. They also edit the year, studio and description. What you change by hand wins over the tags. *Write into the tags too…* copies the details into the songs.
- **Art from proper sources:**
  - Games: the IGDB cover and artwork (or a screenshot) as a background, and SteamGridDB's or Steam's hero picture.
  - Movies: TMDB's poster and backdrop.
  - Anime: AniList's banner.
  - Franchises: IGDB's franchises and collections (the cover and artwork of the best-known game), TMDB's collections, and Wikipedia.
  - A franchise's or a title's page has its own background.
- **Category names in capitals:** *Appearance › Library › Names in capitals* writes MODERN, CLASSICAL, SOUNDTRACKS and the periods in capitals.
- **Words follow the tab, everywhere:** the filter (*Show franchises*, *Show composers*), the favorite toasts (*Franchise favorited*) and empty names (*No franchise*) use the tab's noun. The artist's videos aren't offered on franchises and titles.
- **Shorter, clearer settings:**
  - *Tags and files › Categories* is now *Folders*, *In the library*, *Classical* and *Soundtracks*. Its rows are *Folder categories*, *New classical music*, *Find soundtracks*, *Tabs…*, *Works from MusicBrainz*, *Work details*, *Look up soundtracks*, *Download art*, *Keep details in*, *IGDB client ID*, *TMDB key* and so on.
  - *LT / RT* and *Soundtrack pictures* moved to *Appearance › Library*, next to *Category highlight*, *Highlight color* and *Search button*.
  - The Soundtracks *Tracks* tab can be turned off in *Tabs…*, like the others.

## 2.0.14 (unreleased)

- **The pictures' shape:** games, movies, shows and franchises can show their pictures in their own shape (the whole picture, nothing cut) or as a preset: square, poster (2:3), box (3:4), 4:3 or wide (16:9). It is set in the view options (*Look › Picture shape*), and each tab keeps its own. It applies to the title tiles, the cards in a list, and the franchise cards, which now show a picture of that shape and no longer a person's round photo.
- **Each category organizes its files its own way:** *Tags and files › File organizing* has a part for Modern, Classical and Soundtracks. Each has its root folder, naming pattern, a preview of a sample song of that category, its own **field rules** (soundtracks start with Game → Games, Movie → Movies, TV → TV Shows) and *Organize this category…*. Moving or copying and the empty folders are shared.
- **Change what something is:** *It's a: Game / Movie / TV / Anime* is right in an album's or a title's options. ← → changes it, it is written into the songs' tags, and the album moves to the right tab.
- **What is found can go into the tags by itself:** *Write what is found into the tags* (*Tags and files › Categories*, off) writes the franchise, soundtrack for and type into the songs as soon as they are found.

## 2.0.13 (unreleased)

- **Soundtracks find themselves:** songs that look like soundtracks go into Soundtracks with no folder or tag needed. The signs are the release type Soundtrack, a genre like Soundtrack, OST, Video Game Music or Anime, or an album named "… Original Soundtrack", "OST", "Music from the Motion Picture…". (*Tags and files › Categories › Soundtracks: find them by themselves*, on.)
  - The same for classical music, by its genre (Classical, Baroque, Opera) or a work. It is off at first.
- **…and are filled in by themselves:** each soundtrack album is looked up online by its name ("Final Fantasy VII Original Soundtrack" → "Final Fantasy VII"). The lookup finds the game, movie, show or anime it is for, its year, studio, description and cover, and its **franchise**. The franchise gets a description, a year and a picture. Everything is found once and kept (`soundtracks.json`, `franchises.json`, `soundtrack_art`).
  - The sources follow **Playnite's** metadata extensions for games: **IGDB** (needs a free Twitch client ID and secret), **Steam's store** (no key), **SteamGridDB** covers (free key).
  - For movies and shows they follow **Media Center's** code: **TMDB** (its key, or the Videos' key), **TVmaze**, **AniList**.
  - **Wikipedia** and **Wikidata** fill what is missing, above all the franchise.
  - What is found shows at once, without writing anything. *Write what was found into the tags…* saves it (FRANCHISE, SOUNDTRACK FOR, SOUNDTRACK TYPE). *Search for it again…* takes other words.
  - Settings: find what they are for, download covers, download descriptions, the pictures (their own cover or their first album's), and the IGDB, SteamGridDB and TMDB keys. Each setting explains itself.
- **Shown where it belongs:**
  - A game's tile shows its own cover and year.
  - A title's page shows what it is, its studio and franchise, and its description.
  - A franchise's card shows its picture, and its page shows "since 1987" and its description.
- **New view, Cards in a list:** one card per row, with the picture, the name, a line about it, the counts or year in the category's color, and a few lines of description (the game's, the franchise's, the work's, or the artist's biography). It works for every list: artists, composers, franchises, albums, works, games.
- **The selection is the same everywhere:** library rows (franchise shelves, works, albums, artists, tracks) draw their side bar themselves, so their left corners are rounded like the menus and the settings.
- **New selection style: side bar + fade** (*Appearance › Lists and selection › Selection highlight*, and for the category buttons).

## 2.0.12 (unreleased)

- **View options are grouped like the item options:**
  - *Search* first.
  - **Look**: view, size, pictures, reset this tab's view.
  - **Sort**: by, order, then by, then order.
  - **Show**: favorites, periods, rated albums.
  - At the end: the artist's videos, the queue, new music.
- **The button guide fits the screen:** when it is wider than the window, it gets smaller (*Settings › Appearance › Buttons & hints › Button guide: fit the screen*, on).
- **Soundtracks, made easier to fill in:**
  - **Soundtrack details…** in an album's, a title's or a franchise's options sets the franchise, what it is for (the game, movie or show) and its type (Game, Movie, TV, Anime) for every song at once.
  - **Look up on VGMdb or Discogs…** (*Tags and files*, for songs already in the library) works like *Look up on MusicBrainz…*: pick the release, see the changes, apply, cover included. Its list of results can switch to MusicBrainz, VGMdb or Discogs, or take a link.
  - **An album without a Soundtrack type** is put in Games, Movies or Shows & anime from its genre or its name ("Video Game Music", "Original Game Soundtrack", "Anime", "Motion Picture").
  - A title's options can edit all its songs' tags at once.
- The Tags page explains how the Soundtracks category is built (the three tags, where each shows, how to fill them in).

## 2.0.11 (unreleased)

- **Search button without its box:** *Settings › Appearance › Library › Search button: background* (off: only the magnifier and what is searched).
- **The options menus are in one order everywhere:**
  1. the track;
  2. play and queue;
  3. the work or album (*The work's details…*);
  4. the composer, performer, franchise or artist (*Composer's years…*, pictures);
  5. favorites and rating;
  6. tags and files (edit the tags, write the works read from the titles, romanization, tag tools);
  7. playlists and plugins.

  A group with one item still shows it directly.
- **Each category keeps its own place** (from the mockup's notes): switching with LT / RT goes back to that category's last tab and where you were in it. The last tab is kept between sessions too.
- **The search looks in all three categories:** while searching, each category shows how many songs it has for the search ("Classical 12"). When the one shown has nothing, it says where there is something ("Found in: Classical (12), Soundtracks (3)"); LT / RT go there.

## 2.0.10 (unreleased)

- Fixed the 2.0.9 build (a leftover list of tab names had the same name as the new one).

## 2.0.9 (unreleased)

- **No more pill look:**
  - The category and period buttons have no rounded track behind them.
  - The chosen one is marked like the lists' selection (your *Selection highlight*), in the category's color by default; any selection style can be picked instead. The search button and the review's buttons follow too.
  - The LT / RT and LB / RB marks are the real button glyphs of your controller style.
- **The count no longer sits under the tabs:** it moved to the top right, beside the search. When the tabs don't fit, they get smaller.
- **Opening a composer opens their works.** Every classical song now belongs to a work:
  - its WORK tag;
  - else read from its title ("Symphony No. 5 in C minor, Op. 67: I. Allegro con brio" → the work, movement I "Allegro con brio");
  - else, for a title that is only a movement ("I. Allegro"), its album's work;
  - else the song is a work of its own.

  *Write the works read from the titles into the tags…* (composer or work options) saves them as WORK, MOVEMENTNAME and MOVEMENT.
- **More tags for classical music**, in the tag editor and in the review: catalogue number (`OPUS`), key (`KEY`), composed (`COMPOSITIONDATE`), movements in the work (`MOVEMENTTOTAL`), orchestra/ensemble (`ORCHESTRA`), soloists (`SOLOISTS`), choir (`CHOIR`), arranger, lyricist/librettist, subtitle, composer (sort).
  - Editing a composer, a work or a classical album at once now shows the classical fields (composer, work, catalogue number, key, composed, conductor, orchestra, soloists, choir, category).
  - Soundtracks show theirs (franchise, soundtrack type and title).
  - The work's page uses these tags first, and *The work's details…* writes composed, catalogue number and key into the songs' tags (the description stays the app's own).
- **Soundtracks like the mockup:**
  - The Games, Movies and Shows & anime tabs show **titles**: the cover, how many albums, the name and year · composer. A opens the title's albums.
  - A franchise's page and a title's page have their name across the top ("‹ Franchises · Final Fantasy · 9 titles · 21 albums · games, movies") in place of the side panel, with the cover as the background.
  - Franchises never get a person's photo (only their covers).
- **Tabs can be turned off, per category** (*Settings › Appearance › Library › Tabs…*, also in *Tags and files › Categories*). Classical's **Tracks** tab and Soundtracks' **Composers** tab are off by default. The old *Favorites tab* switch is part of it.
- **Fixed:** the Tracks tab of Classical and Soundtracks listed every song in the library; it now lists only that category's.
- **Settings reorganized and explained:**
  - The chosen setting shows a sentence or two about what it does, under the list.
  - *Tags and files › Categories* has three parts: Folders, In the library and From the internet.
  - The library's look for categories is in *Appearance › Library › Categories*.
  - The review's button look is in *Tags and files › New music*.
  - Long names were shortened.

## 2.0.8 (unreleased)

- **Each tab has its own view, in each category.** View, size, pictures and sort are kept per tab, and the pages under a tab (a composer's page, a work's page) have their own. Until a tab is changed, it uses the general setting. *Reset this tab's view* is in the view options.
- **New views:**
  - **Cards**, for composers and other artists: picture, name, years and period, and counts in the category's color.
  - **Names only**: lists without pictures.
  - **Works by form**: a composer's works under Symphonies, Concertos, Chamber music…, each with its key facts and its recordings' covers. In the Works tab, the works are grouped by composer (or by form, when sorted by form).
  - **Shelves**: a franchise's games, movies and shows, each with its albums side by side; ← → choose the album.
  - Every list can turn its pictures off.
- **A work's page, like the mockup:**
  - At the top: its title, composer, when it was composed, its form, catalogue number and key, and a few lines from Wikipedia.
  - Below: its recordings as cards (cover, conductor, orchestra, year), with the chosen recording's movements under them, numbered I, II, III with their own names.
  - LB / RB or ← → change the recording, and ↑ reaches the cards.
- **Works' details** come from MusicBrainz (when composed, key), Wikidata (inception, first performance, catalogue number) and Wikipedia (the description, in the app's language when it has the article). They are looked up once and kept in `works.json`. The catalogue number and key are also read from the title. *Settings › Tags and files › Categories › Works' details from the internet*. Rate Your Music has no public interface, so it isn't used.
- **Edit from the tab:**
  - *Edit the composer's tags…*: every song of the composer at once in the tag editor (also for artists, performers and franchises).
  - *Composer's years…*: by hand; the period follows.
  - *The work's details…*: when composed, catalogue number, key and description. Typed-in values are kept and win over what was found.
- **Names follow the tab:** Composer options, Play this composer, Favorite work, Movement options, "12 composers", "40 works", "4 movements"; sort fields too (Composer, Franchise, Number of works, Year of birth, Year composed, Form, Number of recordings).
- **The period and category buttons work with the controller:** ↑ from the top of the list reaches the period buttons, ↑ again reaches the categories, ← → choose, A presses, ↓ or B go back.
- **The buttons' look can be chosen**, like the selection highlight. *Appearance › Lists and selection › Buttons* has a look (solid, tinted, outline, glass, dark, underline, text only) and a color (each category's own, the text, the cover's, or a fixed color) for the category and period buttons, and the same for the new-music review's buttons.
- **A search for the mouse** at the top right of the library: a bar showing what is searched (✕ clears it), or only an icon, or off (*Appearance › Lists and selection › Buttons › Search for the mouse*).
- **Release types capitalized:** album → Album, ep → EP, dj-mix → DJ-mix, "album; live" → "Album; Live". It happens in *Tag fixes* (on by default), in file names (so `ep` becomes the "EPs" folder), and in how the library shows them.
- **Soundtracks from VGMdb and Discogs:**
  - The review has *Other sources…*: search VGMdb or Discogs, or paste a VGMdb, Discogs or MusicBrainz link.
  - A release found there is matched to the songs and shown like a MusicBrainz one, with its cover. VGMdb also fills the soundtrack's title and type (Game, Anime, Movie).
  - Discogs' search needs your personal token (*Settings › Tags and files › Categories › Discogs token*); a Discogs link works without one.
- New page: [Design conventions](docs/design-conventions.md), the rules new screens, menus and features follow.

## 2.0.7 (unreleased)

- Fixed the 2.0.6 build (artist years and period on artist cells).

## 2.0.6 (unreleased)

- **Categories look like the mockup:**
  - **Category switch:** a pill bar above the tabs: LT · Modern · Classical · Soundtracks · RT. The category shown is in its color (blue, gold, violet), and so is the current tab's underline.
  - **Classical tabs:** Composers, Works, Performers, Albums, Tracks, Favorites.
    - Composers show their years and period ("1770–1827 · Classical"), from MusicBrainz, looked up once and kept in `composers.json`.
    - Period chips under the tabs (All periods, Baroque, Classical, Romantic, 20th century…) filter them; on a controller, the filter is in the view options.
    - A composer's works are in order of form (symphonies, concertos, sonatas, chamber, piano, suites, operas, sacred works). Each shows its form and how many recordings it has.
    - Performers are conductors (else the album artist), with their albums.
  - **Soundtrack tabs:** Franchises, Games, Movies, Shows & anime, Albums, Composers, Tracks.
    - A franchise's albums are in order of medium (games, then movies, then shows), then by year.
    - Each album shows its medium.
  - Playlists stay in the Modern category; the Playlists shortcut opens it there.
- **The review of new music is now a full screen:**
  - **Layout:** the releases waiting are on the left (category color, song count, MusicBrainz state, ready/later). The chosen release is on the right, with the cover now and the new one side by side, its MusicBrainz match, and buttons for every action.
  - **Song compare:** each song lists the fields that change, **now → new**, in three columns. Search (the button) shows every field instead.
  - **Controls:** LB / RB go to the previous or next release. Selecting a song edits it. X (add to queue) adds all the ready releases.

## 2.0.5 (unreleased)

- **Library categories: Modern, Classical and Soundtracks** (Music Player). See [Categories](docs/tagging.md#categories).
  - In the library, **LT / RT** switch category; the line under the tabs shows which one you're in. The setting *LT / RT in the library* gives the letter jump back.
  - **Classical:** the tabs are Composers, Works, Tracks, Playlists and Favorites. A composer's page lists their works. A work's page lists every recording of it, each under a heading with who plays it (conductor · orchestra · album · year), with the movements in order. Albums show how many recordings they have.
  - **Soundtracks:** the tabs are Franchises, Albums, Tracks, Playlists and Favorites. The Albums filter (in the view options) adds Games, Movies, and TV and anime.
  - **How a song gets its category:** each music folder can be given a category (*Settings › Player › Music folders › a folder › Category*). A song's `CATEGORY` tag wins over its folder (track options › *Tags and files › Category…*).
  - **Per-category settings** (*Settings › Tags and files › Categories*): root folder, naming pattern and new music folder for Classical and for Soundtracks. Default patterns:
    - Classical: `$if2(%composer%,%albumartist%)\[%work%\]%album%\$num(%track%,1). %title%`
    - Soundtracks: `$if2(%franchise%,%albumartist%)\%album%\$num(%track%,2). %title%`

    Organizing, cleaning and the new music review use each song's category.
  - **Classical tags to remove:** a list of its own. It starts as the main list without the fields classical music uses (composer, conductor, ensemble, performer, work, movement…, marked ♪).
  - **New tags:** `WORK`, `MOVEMENTNAME`, `MOVEMENT` (as Picard writes them), `FRANCHISE`, `SOUNDTRACK TYPE`, `SOUNDTRACK FOR` and `CATEGORY`. They're editable in the tag editor and the review, and can be used in patterns (`%work%`, `%movementname%`, `%movement%`, `%franchise%`, `%soundtracktype%`, `%soundtrackfor%`).
  - **MusicBrainz for classical:** it fills in the composer, work, movement (name and number) and conductor from MusicBrainz's work and recording links (*MusicBrainz: composer, work and movement*, on).
  - **The review** shows and changes each release's category (from its new music folder), with the classical or soundtrack fields in *Album details*.
- **Comparing covers:** when you search for a cover (tag editor and review), the cover the songs have now comes first, with its size. In the review, MusicBrainz's cover is shown too. Picking the current one keeps it.
- **Saving edited lyrics:** the synced lyrics editor (and syncing by hand) now asks where to save: `.lrc` file, in the song file, or both (your default is marked). Saving replaces old embedded synced lyrics (`SYLT`), which used to keep showing instead, so shifted or edited timings now stick. The old `.lrc` is kept as `.lrc.bak`.

## 2.0.4 (unreleased)

- **Review new music** (Music Player): the new music folder now puts new releases in a review instead of adding them by itself. The old way stays as a setting: *Settings › Tags and files › New music › New music: Add automatically*. See [The review](docs/tagging.md#the-review).
  - The app looks up each release on MusicBrainz in the background and suggests a match when it's sure.
  - For each release you can:
    - pick or change the MusicBrainz release (or search with other words);
    - choose the cover: keep the current one, take MusicBrainz's, search the tag editor's sources (shown as pictures), or pick a file;
    - edit the album details (album, album artist, year, genre, release type, label);
    - edit any song's title, artist and numbers;
    - add it now, mark it ready, leave it for later, or refuse it.
  - Refused files go to a `_Refused` folder (or stay where they are, or go to the Recycle Bin).
  - Adding writes the tags and the cover (undoable), then runs the cleanup, lyrics and organizing.
  - Opens from the library's options (with how many releases wait) or from the settings.
- **Lyrics options on Now Playing:** *Find lyrics…* for the playing song and *Share its lyrics on LRCLIB…*.
- **Shift all lyric lines:** in the synced lyrics editor's menu, *Shift all lines* (← → by 0.1 s, or A for an exact number of seconds) and *Shift this line and the next ones*.
- **Lyrics messages:** searching by hand now says how many versions were found (and how many are synced). Messages for automatic downloads are off by default (*Notify on automatic downloads*).
- **Open folders in:** Windows Explorer or the app's own file browser (*Settings › Tags and files*). In the app's browser, picking a song plays it, and any other file opens in its Windows program.
- **Simpler setting names** across *Tags and files*:
  - the sub-menus are now Unwanted tags, Tag fixes, File organizing, Lyrics download, Romanization and translation, MusicBrainz, and New music;
  - rows are shorter: *Automatic lyrics download*, *Automatic tag cleanup*, *Naming pattern*, *Field rules*, *Library root folder* and so on.

## 2.0.3 (unreleased)

- **Share lyrics on LRCLIB:** a song's *Tags and files* menu has *Share its lyrics on LRCLIB…*. It asks first, with Cancel first. It sends the song's own lyrics (its `.lrc` or synced tag first, else the plain text) with the title, artist, album and length, so everyone can download them. LRCLIB's anti-spam challenge is solved in the background in a few seconds.
- **A message when lyrics are fetched by themselves:** found (from which source, synced or plain), not found, or instrumental. It can be turned off: *Settings › Tags and files › Lyrics from the internet › Say when lyrics were or weren't found*.
- **Open the file's folder:** in the library's options for a song, album, artist or disc (*Tags and files*). It opens the File Explorer with the song selected. It works in the MusicBee mode too.
- The library's *Tagging* menu group is now **Tags and files**.

## 2.0.2 (unreleased)

- **Lyrics from the internet** (Music Player). Sources: LRCLIB, NetEase Cloud Music, Musixmatch, QQ Music, Kugou, Megalobiz, Genius and lyrics.ovh. They're tried in your order, and synced lyrics win over plain text. See [Lyrics download](docs/tagging.md#lyrics-download).
  - **By themselves:** a song that starts without lyrics gets them in the background, and they show up right away.
  - **Many songs at once:** *Find lyrics for these songs…* in an album's, artist's or disc's *Tags* menu, for the songs without lyrics or for all of them.
  - **One song:** *Find lyrics…* in its *Tags* menu shows every version found (source, synced or plain, first line). You pick one, then pick how to save it.
  - **Saving:** a `.lrc` next to the song (`.txt` for plain text), in the song file, or both. The setting decides for background and many-song downloads, and for one song you choose each time.
  - **New music** from the new-music folder gets its lyrics before it's put in place.
  - **Skipped by themselves:** genres you choose (Classical and Instrumental by default), songs a source says are instrumental, and songs nothing was found for lately (tried again after 30 days by default).

## 2.0.1 (unreleased)

From this version on, each build gets its own number (2.0.1, 2.0.2…).

- **Names in other forms** (Music Player, *Settings › Tags and files › Names in other forms*). The artist, title and album can be written romanized or translated. The album artist stays in the original name (or gets it, when empty). The artist sort and album artist sort tags can match the Latin forms. The title's romanization and translation can be kept in `ROMANIZED` / `TRANSLATED`. You choose the language for translations, and whether names already in Latin letters are translated. This is applied by *Clean the tags* and after MusicBrainz. *Edit the translation* in the library's *Tags* menu sets your own. See [Tags and files](docs/tagging.md#romanization-and-translation).
- **Romanized and translated names in file names:** `%artist_romanized%`, `%album_translated%`, `%title_romanized%`… for any field, and `%romanized%` / `%translated%` for the title (empty when they would repeat it, for `%title%[ (%romanized%)]`). They are looked up before the files are named.
- **Extras for fields** in file names: a field can become other text, per value or for any value, with `{value}`, `{plural}`, `{upper}`, `{lower}`, `{caps}`. By default the release type turns into **Studio Albums**, **Live Albums**, **EPs**, **Singles**, **Compilations**…, so the pattern is just `%albumartist%\%releasetype%\%album%\…`. See [Field rules](docs/tagging.md#field-rules).
- The tag editor shows the sort fields (artist, album artist, title, album) and the romanized and translated titles, when a file has them.

## 2.0.0 (unreleased)

**The player no longer needs MusicBee.** It has its own engine and library (the *standalone* mode, now the default). MusicBee is still there as a mode you can choose (Settings › Player and library › *Who plays the music*):

- Music plays through VLC, which the app already ships for the videos. Shuffle, repeat, the queue, ratings, favorites, ban, play and skip counts, lyrics (`.lrc` and the other sidecar files, the tags, timed MP3 lyrics), covers (inside the file or in the album's folder), the tag editor with backups and undo, and the cover search all work without MusicBee. The queue and the playing position come back when the app opens again. ReplayGain is optional.
- Tags are read and written with TagLib# (MP3, FLAC, M4A/ALAC, Ogg, Opus, WMA, WAV, AIFF, APE, WavPack and others), including the disc name, release type, media, label, mood and publisher.
- **Your MusicBee library becomes the player's own:** every song with all its tags, rating, love/ban, play and skip counts, last played, date added, and the playlists. It is read from MusicBee itself when MusicBee is open (through the plugin), or else from the iTunes XML file MusicBee can export. Another option opens MusicBee hidden, reads it and closes it, either on every start or just once.
- **On startup it brings in what is new in MusicBee.** Only what changed in MusicBee since the last sync is applied, so ratings and edits made in the player are kept. Plays counted in both add up.
- **Music folders:** besides MusicBee's files, add folders (with the app's folder browser); they are scanned for new, changed and removed songs when the app opens, or on demand. A drive that is not plugged in does not empty the library.
- The first time the standalone mode starts, it offers to import MusicBee's library, choose music folders, or keep using MusicBee.
- **What's playing is shared with Windows and other apps**, like MusicBee does: the Windows media overlay, lock screen, keyboard media keys and apps that read the system's "now playing" (title, artist, album, cover, position; play/pause/next/previous/stop/seek work back). Videos too.
- **Tags and files** (Music Player, new: *Settings › Tags and files*, and *Tags* in the library's options menu). See [Tags and files](docs/tagging.md).
  - **Unwanted tags:** pick which fields are junk, from about 90 known ones or any name you type. You can also bring in an Mp3tag action (.mta): the fields of its "Remove fields" steps are added. They are removed from every kind of tag (ID3v2 and TXXX, Vorbis, MP4 and iTunes fields, APE, WMA), with the old ID3v1 tag if you like. *Clean the tags* does it on demand; by itself for new music (the default), or also for every song saved in the tag editor.
  - **Tidy-ups**, each toggleable: the year as 4 digits, `_` and `%20` as spaces, Feat → feat / Vs → vs / Dj → DJ / Mc → MC, the publisher as the label, no double spaces, track numbers without zeros. They can be undone like tag edits.
  - **Rename and move into place** with an Mp3tag-style pattern:
    - `%albumartist%\%album%\$num(%track%,2). %title%`, with `$if2`, `$upper`, `$replace`, `[optional parts]`…;
    - ready-made patterns, your own, and a live example;
    - a root folder (the first music folder by default);
    - **move** (the default) or **copy**;
    - lyrics files go along and the album's pictures are copied;
    - empty folders are deleted;
    - the library, playlists, queue and history follow the files.

    It always shows what will move before doing it, with Cancel first. Optionally, songs move by themselves after a tag edit.
  - **MusicBrainz:**
    - looks albums up and fills in title, artist (as credited or main only), album, album artist, year (first release or this edition, or the full date), numbers, label, release type, media, disc name and genres, each field toggleable, plus the cover from the Cover Art Archive and optional MusicBrainz IDs;
    - **show me first** (the releases, then the changes song by song, old → new, then Apply / another release / skip) or **apply when sure** (only when every song matches; otherwise it asks);
    - the changes are backed up and can be undone.
  - **New music folder:** point it at your download folder. New songs are taken in once their downloads finish. They are cleaned, looked up on MusicBrainz (only sure matches) and renamed and moved into your library. Each step can be turned off. In copy mode, the originals stay as they were for the download app.
- **Media Center:**
  - **A home screen of its own.** It no longer copies the music player's menu. A film's backdrop fills the screen (still, behind everything), with its title, details and story over it. Below it are the library's categories (plus search, settings and exit) and shelves of posters: Continue watching, Recently added, Favorites, and Not watched yet. Pick a poster and its backdrop and story come up; A plays it. Settings › General › *Start screen*: Home or Library.
  - **It shares what's playing** with Windows' media controls, and has the control API on its own port (8976). Settings › Sharing and control.
  - **Only video settings:** the music settings (Now Playing, music library, lyrics, visualizer, queue, MusicBee...) are gone from Media Center, and a few are renamed for videos (accent color from the poster, poster backgrounds...). Grouping by artist and the music-video options stay in Music Player only.
  - **Favorites tab** in the library (after Continue) and a *Favorites* button on the home screen.
  - **Turn tabs and buttons off:** *Settings › Videos › Library tabs* for the library's tabs, *Settings › Home screen* for the home screen's buttons.
  - **Home screen options** (*Settings › Home screen*): hide the app's name; *Bold* shelves (bigger posters with titles, on a panel, bigger shelf names); a *See-through* highlight for the chosen button instead of a solid color.
  - **All the home screen's buttons fit:** the row gets smaller when there are many (Exit was cut off).
  - **Titles: translated, original, or both**, like the romanized names of the music player: 進撃の巨人 (Attack on Titan) or Attack on Titan (進撃の巨人). *Settings › Videos › Information › Titles* (replaces *Titles in their own language*).
  - **No MusicBee left:** no "Connecting to MusicBee" on the splash or the status line, no music shortcuts on the controls page, and the controls and menu settings are named for videos (*Video options* instead of *Track options*).
  - **The YouTube music-video plugin is not loaded** in Media Center (it stays in Music Player).
- **Subtitle files that did not show (.srt):** the app now finds them itself and adds them when the video starts: `Movie.srt`, `Movie.en.srt`, `Movie.English.forced.srt`, any subtitle when the video is alone in its folder, and the `Subs` / `Subtitles` / `Sub` / `Legendas` folders, `Subs\Movie\` included. VLC's own guessing (which missed names that were not exactly the video's) is off. A file found this way is not replaced by the preferred subtitle language.
- **OpenSubtitles** is opensubtitles.com (the new site; the old .org has no API keys). The setting says so and where to make the key.
- **The site keys are shared by both apps** (TMDB, Fanart.tv, TheTVDB, OMDb, Discogs, TheAudioDB, OpenSubtitles): typed once, they work in Music Player and Media Center (`%AppData%\HtpcShared\keys.json`).
- **A new sound pack, modern**, replaces the five old synthesized ones (crystal, soft, click, retro, subtle): soft tactile ticks to move, small wooden-glass notes to choose, airy swishes to open and close, a warm chord at startup.
- **Subtitles:** the subtitle file next to the video is now given to VLC with the video, before it plays (it was added afterwards, which did not always show it), and paths with Japanese or other non-Latin letters are written the way VLC expects. With a preferred subtitle language, a video whose only subtitle track has no language in its name (many .mkv files) gets that track. The trace now lists the subtitle tracks and which one is on.
- **Media Center:**
  - **A TV show's or anime's own cover and backdrop:** the show's options › *Choose a cover…* / *Choose a backdrop…* (search, a picture file, or one of its episodes' pictures). The home screen shows episodes with their show's cover.
  - **Home screen:** Up goes straight back to the buttons from any shelf (LB / RB change shelves); the Favorites shelf is gone (there is a Favorites button); the film's text always fits above the buttons, with a soft shadow, so the bold shelves no longer push it under the top bar.
- **IMDb as a source (both apps), no key needed:** films get their IMDb id, year and poster from it (OMDb, with its free key, then adds the IMDb rating and plot by that id); *Fix the match* lists IMDb results; IMDb is a picture source for covers. *Settings › Videos › Information › IMDb*.
- **Search with translated names** (*Settings › Videos › Information*): 幻之光 (Maborosi) is looked up as "Maborosi", a show by the name the sites gave it. *Fix the match* now offers the translated name, the original one and the folder's, plus *Search for something else…*.
- **Subtitles:** the subtitle tracks are matched to the preferred language by the language code inside the file (VLC names tracks in the system's language, so "Inglês" did not match "en"). The trace now lists every subtitle track with its language, which one is on, and what VLC says about subtitles in the first seconds.
- **Media Center:**
  - **Seasons:** opening a show with several seasons lists its seasons first (*Settings › Videos › TV shows and anime › Show the seasons first*). Each season can have its own cover and its own name (the season's options).
  - **Episode numbers:** 1x01, *Episode 1 - Title*, E01, EP1 or 1. (*Settings › Videos › TV shows and anime*).
  - **The same options everywhere:** shows, seasons, collections, groups and sets have what a single video has: mark watched or not, favorites, category, download the information again, delete the information, organize the files, remove from the library.
  - **Edit names:** a show's translated and original names (*Change the names…*, kept when information is downloaded again), a season's name, a video's original title and an episode's title. Episode titles follow the *Titles* setting too.
  - **The mini player, redesigned:** a 16:9 card in the look of the home screen. With nothing playing it is *Now watching*: the backdrop of what you were watching (or the newest film), its title, details and where you stopped; ← → other films, A plays, Y opens Media Center. With a video in the background it is the floating video, as in Music Player. Its menu and settings have nothing about songs (no lyrics, albums, tracks or ratings); the Mini player settings are back in Media Center' Settings.
  - **Hold Back on the home screen** for the mini player, with the bar filling along the bottom (*Settings › Home screen*).
  - **Nothing cut at the edges:** the chosen poster on the home screen's shelves grows without being cut on the sides or the top; the video player's button guide gets smaller instead of running off the sides and has more room at the bottom.
- **Subtitles that were chosen but not drawn** (a film's `.srt` with a Japanese name, an embedded track): with hardware decoding, VLC draws subtitles on the graphics card's picture, which the app's own video surface cannot show. When a subtitle is expected (a file next to the video, a preferred subtitle language, a disc) the video is now decoded by the processor; turning subtitles on later restarts the video at the same spot in that mode. The preferred subtitle language accepts several languages (`pt, en`), tried in order, and a video with a single subtitle track uses it.
- **Playlists (both apps):** create, rename and delete playlists, add a track (*Track options › Playlists › Add to…*, or *New playlist…* from a track) and remove it (the playlist's options). In the MusicBee mode, renaming makes a new playlist with the tracks and removes the old one.
- **More picture sources for artists and backgrounds:** Apple Music, Deezer (backgrounds too), Wikipedia (in the artist's language), Kpop Wiki, J-Pop Wiki and generasia, beside TheAudioDB, Fanart.tv and Discogs. The Apple Music and wiki pictures are read from their public pages, not an official picture service.
- **Submenus look like submenus everywhere:** every option that opens another list has the accent arrow, and with *Mark settings groups* it is also bold, colored and moved to the right, like the settings.
- **Media Center:**
  - **Options named for what they are:** *Show options*, *Anime options*, *Season options*, *Film options*, *Episode options*, *Collection options*..., organized into submenus: *Title*, *Pictures*, *Information*, *Organize*.
  - **Title and translated title:** a video, an episode or a show has its title and its translated title, both edited from its options (*Title* submenu) instead of *Change the title / Change the original title*. A show's names are edited from the show itself, for all its episodes at once (anime, TV shows and everything else).
  - **Extras and OVAs:** OVAs, OADs, specials, openings, endings, PVs and extras (by name, or in folders like `Extras`, `OVA`, `Specials`) go in an *Extras* entry of their season, or *OVAs and specials* in the show, instead of being mixed with the episodes or shown as shows of their own.
  - **Show the seasons:** *When there are several*, *Always* (even with a single season) or *Never* (*Settings › Videos › TV shows and anime*).
  - **Keep playing when leaving the player** (*Settings › Videos › Playback*): Back leaves the video playing behind the menus, and *Now watching* (home screen, mini player) brings it back.
  - **The mini player's main page is Now watching:** what is playing first (with its progress bar), then *Now watching* (the video in the floating mini window, which takes the video's shape), *Settings* and *Exit*. Hold Back to return to the full screen. The *Open Media Center* button is gone, and Back there no longer closes the window.
  - **No music words left in the settings** (track, album...).
  - **The home screen's shelves reach the edges of the screen:** the chosen poster is no longer cut before the edge.
- **Mini player:** the pin and close buttons work again (the window's drag took their clicks). Music Player and Media Center keep their own mini window places; Media Center starts at the bottom left.
- **Subtitles show sooner:** the preferred subtitle and audio languages are given to VLC as the video opens (it picks the track itself), and the app's own check comes after half a second instead of a second and a half.
- **Playlists:** *Delete* asks a simple question (Cancel / Delete it) instead of opening a menu. *Settings › Player and library › Bring in MusicBee's playlists* can be turned off (only the songs come in).
- **Music Player's mini player hides the main window again** when *Hide the main player* is on (it could stay open).
- **Media Center:**
  - **Join two shows** (*Show options › Organize › Join with another show…*): the same show in two folders or with two names becomes one, and stays one after a rescan. Shows with the same name are listed first (★). *Separate the joined shows* undoes it.
  - **Size of the covers** in the library: small, medium, large or very large (*View options*, or *Settings › Videos › Information*).
  - **Choose what the information shows** (year, category, episode, length, rating, genres, director, file, where you stopped, watched, the other title, story), on the home screen and in the library: *Settings › Home screen*, *View options › What the information shows*.
  - **The year in the searches** can be turned off (*Settings › Videos › Information › The year in the searches*): the searches offered for the information and the covers are then just the title.
  - **The mini mode has the library:** a *Library* button on its main page (tabs for films, TV shows, anime and other videos; a show opens on its episodes; A plays in the mini window).
  - **The mini mode's Now watching shows the video** (the picture did not come to the floating window), and coming back from full screen no longer leaves the card's text laid out in the video's window shape.
  - **Home screen shelves:** the posters are no longer cut off past a point (the row was clipped at its own width and the cut moved with it), and the row only slides when the chosen poster would leave the screen, instead of moving at every step.
- **Media Center:**
  - **The library's posters no longer move up and down:** the information under them has a fixed height (a long story is cut there). **Y / triangle shows the full information** (the whole story, cast, director, collection, file...) over the library; it is in the button guide.
  - **Titles: 幻の光 · Maborosi · 1995** on the home screen and in the library: the title, then the other name smaller and thinner, then the year (as small, bolder). The titles setting decides which name comes first.
  - **More cover sizes** in the library: eight, from tiny to huge.
  - **The mini mode's library groups seasons** like the main library (a show opens on its seasons, each with its cover and name; the setting *Show the seasons* is the same).
  - **The mini mode can open on the video playing** (*Settings › Mini player › Open on the video playing*) instead of Now watching.
- **Mini player:** opening it now writes to the trace whether *Hide the main player* is on and whether the main window was hidden, to find why it stays open for some.
- **Renamed: HTPC Player is now Music Player (`MusicPlayer.exe`), HTPC Movies is now Media Center (`MediaCenter.exe`).** The settings, libraries and data folders stay where they were (`%AppData%\HtpcPlayer`, `%AppData%\HtpcMovies`), as do the install folder, the control API ports and the MusicBee bridge. The installer removes the old programs and shortcuts. See [docs/integration.md](docs/integration.md).
- **New icons:** the note and the clapperboard in a circle (they were in a hexagon).
- **Start hidden in the tray**, with no splash screen: `--tray` on the command line, or *Settings › General › Start hidden in the tray*. "Start with Windows" in the installer now starts hidden in the tray, for each app. `--show`, `--hide` and `--exit` show, hide or close an app that is already open.
- **Control API:** `/api/app` (the app, its process, its window), `/api/window` (show, hide to the tray, full screen, mini player, exit), `/api/library` (continue watching, recently added, favorites, films, shows, anime... with their pictures), `/api/poster`, `/api/backdrop` and `/api/play-item`. Media Center's music-only error is now `no_music_in_media_center`.
- **Media Center:**
  - **Splash screen:** a blurred, dimmed collage of the library's posters, or a film's backdrop (a different one each time), blurred and dimmed (*Settings › General › Splash screen › Background*).
  - **The mini mode's episodes in their own shape:** wide pictures (the episode's still, or the show's backdrop), like the library's list of episodes (*Settings › Mini player › Episodes in their own shape*, on by default).
- **Mini player window (both apps)**, in *Settings › Mini player › Window*:
  - **Grows and shrinks from** a point of your choice (bottom right by default, or any corner, side or the center): changing the size, the video's shape or dragging an edge keeps that point where it is.
  - **Place and size relative to the screen** (or exact): the mini player keeps the same place and proportion when the resolution changes.
  - **On every desktop:** the mini player follows you to each virtual desktop.
  - **Resize by the edges:** drag an edge or a corner; it keeps its shape.
  - **Ctrl + / Ctrl − / Ctrl 0** change its size (on by default).
  - **The thin light border is gone** (*Thin border* brings it back).
- **Command line:** `--show-main`, `--hide-main`, `--toggle-main`, `--main-here` and `--mini-here` (bring the window or the mini player to the desktop being shown), `--mini-size=N`. Every argument is listed in [docs/command-line.md](docs/command-line.md). `/api/window` also takes `main-here` and `mini-here`.
- **Blur at the edges** (*Settings › Appearance › Lists and selection › Blur at the edges*): what lists, settings and the library cut at their edges goes out of focus as it fades. Only thin strips at the edges are blurred (not the whole list), so it stays light.
- **The mini player without taking the keyboard:** `--no-focus` (with `--mini`, `--toggle-mini`, `--mini-here`, `--mini-only`), `--mini-nofocus`, `/api/window?action=mini-nofocus` (or `&focus=false`), and *Settings › Mini player › Behavior › Open without taking focus* for everything opened from outside. It shows above the other windows; the game or app in front keeps the keyboard and the controller.
- **Settings:**
  - **Search** at the top of the categories: type a word, and every setting with it (in any category or submenu) is listed under where it lives, ready to change.
  - **Tidier:** more submenus (*Window and startup*, *Mouse*, *Install*, *Video plugin*, *Developer*; the mini player's *Look*, *Now playing*, *Window* and *Behavior*; Music Player's *Your music*, *MusicBee's library* and *Sharing and control*), and shorter, simpler names (*Pop-up messages*, *Remember the window*, *Hold Favorite to ban*...).
- **`--all-desktops=on|off|toggle`** on the command line: the mini player on every virtual desktop.
- **Music Player:**
  - **Videos in the mini player:** *Videos* in its menu (music videos, concerts and DVDs, wide pictures for the videos); A plays one in the mini player.
  - **Rename chapters** (a video's *Chapters › Rename the chapters…*): only in the library, the file is not changed. An empty name gives the chapter its own name back. Media Center has it too.
  - **Covers kept in the library:** album covers (from the songs or their folders) and the video library's pictures that live elsewhere (a poster.jpg next to a video, a picture chosen from a folder) get a copy in the library, used when the original is not reachable (an unplugged drive, a renamed folder).
  - **The song at the top of the mini player's menu** can be hidden (*Settings › Mini player › Look*).
- **Fixed:** a crash when moving the mouse for the first time after the app opened (a number overflow).
- **Lighter sparkle effects:** each spark is drawn once and only moved (no redrawing of the whole layer every frame), dark sparks are skipped, the slow styles run at 20 frames a second, and they rest while the window is minimized or a video is in front.
- **DVDs: picking a chapter or song in the disc's menu** no longer plays the sound for a second, drops it, then brings it back, and the broken grey picture is gone. When the app takes the picture over from the disc menu, it starts the new player at the chosen chapter (a clean start) and pauses the menu's player meanwhile, instead of seeking (a DVD seek shows broken frames and drops the sound). Two players no longer read the disc at the same time for long, so it is quicker too.
- **Change the order inside a collection or a set:** a video's options › *Change the order…*, then the arrows move it and A puts it down. A collection's own options have *Change the order of its videos…*. *Back to the usual order* undoes it.
- **The control API's guide is bundled** with the apps (`Docs\Control API.md` in their folder).
- **Control API for other apps** (Game Bar widgets, Stream Deck, scripts): `http://127.0.0.1:8975/api`, this computer only. What's playing with volume, favorite and rating, a live stream of changes, the cover, and every control — play/pause, next/previous, seek, volume, mute, favorite, ban, rating, shuffle, repeat. See [docs/control-api.md](docs/control-api.md).
- **A video and music never play together:** a video replaces the music as what is playing (the music stops), and starting music closes the video. (Replaces *Pause the music while a video plays*.)
- **Watch linked Music Video** is now the last item of a song's menu (library and Now Playing), outside the categories.
- **The mini player's Now Playing shows the video** while one plays (like the main player); the separate *Video* entry is gone.
- **Choosing a track in the queue keeps the queue as it is** (the tracks before it stay; only the playing track changes).
- **Choosing a track in an album (or playlist, or track list) queues the whole list**, the tracks before it included, and starts at the chosen one — as if the album had been playing and got there.
- **High-quality cover on the album page** (1200 px, loaded after the thumbnail; Settings › Library › pages).
- The plugin is now 2.0.0 (it can export everything MusicBee knows); older plugins still work for the MusicBee mode and for a basic import.

**Videos, DVDs and Blu-rays** (main menu → *Videos*), played inside the player with VLC (LibVLCSharp), without MusicBee:

- A Kodi-style library with tabs for Continue watching, Movies, TV shows, Discs, Collections, Categories and Other videos. It shows posters, backdrops, plot and ratings, and keeps resume points and watched marks.
- DVD and Blu-ray folders, `.iso` images and discs in the drive. A disc's titles are listed as parts to choose from, with the main movie marked. The disc's own menu can be used too. `CD1`/`CD2` and `Disc 1`/`Disc 2` sets play as one movie with parts.
- Information comes from `.nfo` files and local pictures, TMDB, OMDb (IMDb ratings), TVmaze, Wikipedia and Fanart.tv. *Fix the match* corrects wrong matches by hand.
- The player has chapters, audio and subtitle tracks, subtitle files and OpenSubtitles downloads, subtitle timing, speed and picture shape. Preferred audio and subtitle languages are applied when playback starts.
- The controller-friendly file browser from Game Bar is used to choose folders and files.
- In Music Player, Videos holds **DVDs, music videos and live performances**. Folders get one of those categories when they are added, any video can be moved to another category, and videos can be **linked to songs** (by hand, or automatically by artist and title). The Now Playing options list the videos linked to the playing song.
- **Media Center** (`MediaCenter.exe`) is Music Player built for movies, TV shows and anime: the same interface, themes, sounds, settings and controls, without MusicBee, with its own icon, settings and library (`%AppData%\HtpcMovies`). Folders are categorized as movies, TV shows or anime.
- DVD folders, `.IFO` / `.VOB` files and `.iso` images open with VLC's DVD reader (and fall back to the Blu-ray reader and plain playback).
- The player has a control bar (previous, −10 s, play/pause, +10 s, next, volume, subtitles, audio, chapters, more, stop) usable with the controller (X) and the mouse. The subtitles menu covers on/off, tracks, files, downloads by language, timing, size and look. The audio menu has volume up to 150% and audio timing. The More menu adds crop.
- Video is drawn inside the app (VLC only decodes): no external VLC window, and the controls over the video always work. There's a draggable progress bar with a time preview, and VLC errors are saved to `vlc-log.txt`. VLC loads in the background at start-up.
- Choose a cover or backdrop by hand: search iTunes, Deezer, TheAudioDB, TMDB and Wikipedia with any words, or use a picture file.
- Music Player's Videos screen: tabs for Music videos, Live and DVDs, with *View options* (search, group by artist, sort by artist, title, year, date added, rating or last played).
- Videos can be joined into one entry (a set) in both apps; opening it lets you choose which one to play.
- **Videos keep playing in the background:** Back leaves the video playing (with the picture or sound only). The music's Now Playing stays the music's; **Now Playing (Y, or its button) opens the video player again**, and choosing the video again in Videos does too.
- **The mini player becomes a small floating video:** its new *Video* page shows the picture in a themed frame with the title, progress and the app's buttons (previous/next chapter, play/pause, full screen). B goes back to the mini player's menu, where *Video* opens it again; double-click the picture for full screen.
- While a video plays, **its cover sets the app's accent colors** (like an album cover does), back to the music's when it ends.
- **The player's control bar looks like Now Playing's:** the theme's icon pack, the play button in a ringed circle, no boxes, a light glow and a little growth under the mouse, an accent ring for the controller's choice, and the app's progress bar (accent fill and handle, round or square ends as set). The disc-menu strip's buttons match.
- TMDB is now also used for the information on live and music DVDs in Music Player (plot, year, rating, poster, backdrop). The TMDB key is tested when it's entered, and failed downloads are written to trace.log. Videos that already have information need *Get the information again*.
- LB / RB on the Videos tabs no longer skip a song or make the tabs and covers jump.
- **The mini player's video is a real floating video:** the window takes the video's shape and shows only the picture. The title, progress and buttons appear over it on hover. Drag it to move it; B or the menu button goes back to the mini player's menu.
- **The theme follows the playing video** in the main window and the mini player:
  - accent colors, blurred background and color gradient from its cover;
  - with the artist-photos background, the video's artist's photos.
- **Y / triangle never stops a video any more:** it goes to the video wherever it used to open the music's Now Playing. On the controller, Y no longer means "remove" (stop) in the player.
- **Covers from the video:**
  - videos without a cover get a frame of the video automatically (option), replaced by a real cover when one is found;
  - *Choose a cover → A frame of the video*;
  - *More → Use this frame as the cover / backdrop* in the player.
- *Choose a backdrop → The artist's background picture* (the one the music player uses for that artist).
- **Favorites for videos:** the favorite button, the video options and the player menu; a ♥ on the cover; *View options → Only favorites*.
- *View options → Watched marks (✓)* hides or shows the check marks.
- **Pick the artist from the music library** (or from the videos' artists), with search. Artists show their romanization like the music library's artist tab: on the tiles, the artist pages, the pick lists and in search.
- **Organize the files:**
  - moves videos into `category\artist (romanized)\release` folders (pattern editable), with their subtitles, .nfo and pictures;
  - DVD folders move whole;
  - the library follows at once.
- **The information is saved next to each video** in a hidden `.<name>.htpc.json` file, so moved, renamed or re-added videos keep their information, pictures, watched marks, favorites and resume points.
- **Import from Kodi:**
  - Kodi's database (or a videodb.xml export) brings in its information, pictures (from Kodi's own cache), watched marks, resume points and folders;
  - "update" or "replace" the library;
  - the library is backed up first, and *Backups of the library* puts any backup back.
- The player's button guide is the app's own (button pictures, theme text, the guide's position). Under a DVD's menu it sits on a full-width, see-through dark strip that fades out at the top.
- Counting an artist's DVDs: videos joined into one entry count as one.
- *Automatic* picture shape keeps the video's real shape from the start (no change when the first frames arrive; DVDs' wide pixels respected).
- Discs (DVD folders, .iso, .ifo) play exactly as before again. The new picture-shape behavior applies to plain video files only, and automatic frame covers are never taken from discs or while a video is playing. Fixed: DVD menus played with sound but no picture (the guide strip's backdrop took the video's room).
- **A DVD folder that also holds other videos** (.mkv, .mp4, .iso, more discs in subfolders) now shows all of them, not just the DVD.
- **Artist pictures for grouped artists:** *Artist picture…* on an artist's tile offers a picture file, the music library's photo of the artist, one of its videos' covers, or *Automatic*.
- **Romanization from the videos:** *Romanization…* on an artist's tile and *Edit → Romanization of the artist…* change how a name is romanized (the same setting as the music library's).
- **Fast scrolling in long menus** (artists, videos): LB / RB (Page Up / Page Down), or ← → on rows without a value, jump to the previous / next letter, and the letter shows for a moment.
- *Choose a cover / backdrop → The cover (backdrop) of another video…*: the same artist's videos first, with search. The picture is copied.
- **Settings → Videos** works in place: its pages open over the Settings screen, B goes straight back to it, and nothing switches to the Videos page. A folder browser opened from there comes back to Settings when it closes.
- **Organize the files:**
  - *Where* has three choices: each video's own library folder, **the same folder on each drive** (K:\folder for videos on K:, D:\folder for videos on D:), or one folder for all. The choice is remembered.
  - Before anything moves, the library is backed up along with a list of every file's old place. *Backups of the library → Move the files back* puts the files and the library back as they were.
- **Join folders into one** (*Folders and library → Video folders*): several library folders on one drive are replaced by one folder that holds them (their common folder, or one you choose). Every video stays exactly as it was: category, information, pictures, watched marks, favorites. The library is backed up first, and the new folder is scanned for videos the old folders didn't have.
- **Why isn't a file in the library?** (*Folders and library*): pick the file and the app says what happened to it:
  - it's in the library under another title or tab, or is a part of another video;
  - it's outside the library's folders, hidden, taken for a sample, or in a folder the scan doesn't open;
  - its category is left out of the scan.
- *Organize → Separate its parts into videos*: files named Part 1 / Disc 2 in that folder stay separate from then on.
- Videos in "Artist\Live Performances\..." (and DVDs, Music Videos, Concerts... folders) now belong to the artist, not to "Live Performances". Already-scanned videos are fixed on the next scan.
- **Backups:** each backup has its own page (put the library back, move the files back, **delete**), plus *Delete all but the 5 newest*.
- **Choosing a frame from the playing video:**
  - in the player, *More → Choose a frame for the cover…* pauses; ◀ ▶ 1 s, ▲ ▼ 10 s, RB one frame; A uses it as the cover, the options button as the backdrop;
  - *Choose a cover → Choose a frame while it plays…* opens the video that way;
  - *Use this frame* now works in a disc's own menu too.
- **Library folders can have names** (*Video folders → a folder → Name it…*), shown in the folder lists. The folder itself isn't renamed.
- **Delete the information** (*Edit*, or for picked videos), with three choices:
  - keep the title and artist;
  - everything, back to the file name;
  - delete and look it up again.
  A backup is made first.
- **Video settings → Categories:** each category can be left out of the scan, or out of the information look-ups.
- **Folders that were left out are read now:**
  - Folders marked System or Read-only (Windows marks folders whose icon or picture was customized) are scanned and shown in the app's file browser. Only hidden ones stay out.
  - The app accepts paths longer than 260 characters (with Windows' "Enable Win32 long paths" on).
- **The list view** shows an artist's picture (in a square) on artist rows, and pictures fill their box.
- The grid keeps room at its sides, so the picked tile (bigger, with its frame) isn't cut at the edges.
- **Every change of view in the player is a fade:**
  - the disc menu's strip and the player's controls cross-fade;
  - the player's menus fade in and out;
  - the black curtain fades in rather than cutting.
- Fixed: taking a frame of a video for its cover (*A frame of the video*, or the automatic covers) muted the video that was playing. In VLC, muting applies to the whole app.
- **From an artist's page to their videos:** the music library's artist page has a *Videos (N)* button, and the same in its options. It opens the artist's music videos, concerts and DVDs on the Videos page. Names are matched the way the music library spells them.
- *View options → Artists' pictures* on the Videos page: the picture's own shape, square, 16:9, or a DVD case. The picture fills the frame.
- The artist page's *Videos* button, for the controller: press ← with nothing more to the left of the albums, then A (→ or B to leave). There's also a new mappable action, *Go to Videos* (F8 by default), which on an artist's page opens that artist's videos. No count on the button. B on the artist's videos goes straight back to the music library's artist page, without a glimpse of the Videos tabs.
- **Music library: choosing an artist's picture or background**:
  - the options button (or the link under the pictures) searches for something else: a name you type, the romanization, or the name in brackets;
  - the picture sites can be reordered and switched on and off (TheAudioDB, Deezer, Fanart.tv, Discogs, Wikipedia), there or in *Settings → Artist → Artist picture sites*;
  - the small pictures load first, and the full one is downloaded when chosen.
- The picture shapes on the Videos page apply to the list view too (the box takes the chosen shape).
- *View options → Videos' pictures*: the same shapes for the videos' own tiles. Changing back to the picture's own shape now takes effect at once.
- **Covers and backdrops of several videos at once** (*Select several → Cover… / Backdrop…*):
  - one picture file for all;
  - a frame of each video;
  - another video's picture;
  - look them up again;
  - remove them.
- **Organize the files, done properly** (default layout):
  - A release that has its own folder (a DVD folder, a concert's folder with all its videos) moves whole and keeps its name, so its videos stay together.
  - Loose music videos go straight into the artist's folder (no folder per video).
  - The artist's folder keeps the name it already has ("パフューム (Perfume)").
  - Moving into a folder that already exists merges, with no "(2)" copies.
  - The preview lists each destination folder once. Every move is written to trace.log.
  - Use *Backups of the library → Move the files back* to undo an earlier attempt.
- Artist photos and backgrounds for videos now find the artist as the music library knows it ("パフューム (Perfume)" → "Perfume", "ミドリ (Midori)" → "ミドリ"), for *The artist's background picture*, the artist picture and the theme.
- **Tidier menus:** *View options* only has what changes the view (search, sort, group by artist, posters or list, hide watched, select several). Folders, opening a file, discs in the drive and the settings moved to *Library and settings…*, and the settings are split into pages (Playing videos, DVDs and Blu-rays, Subtitles, Information, Picture sources, Site keys). Every sub-menu ends with *‹ Back*, and B goes back one page. The same pages are in the app's Settings screen, under **Videos**.
- **Picture sources:** every source can be turned on or off and put in any order, separately for music videos and live, DVDs and movies. The first one's picture is also used when downloading information.
- Covers in the Videos grid keep their own shape (square, DVD case, wide): the frame follows the picture.
- The player's menus and the disc-menu buttons use the app's menu look (card, header, highlight, sizes).
- Videos fade in from black, and the picture appears only once VLC's first frames have settled (no grey flashes when a disc opens).
- Disc menu → movie: VLC's picture stays on screen until the app's picture is ready at the same point (no black gap or white flash, no jump back).
- Video files open by their path, so names with `[ ]`, `+`, `#` and the like play.
- Covers: Cover Art Archive (MusicBrainz, no key) and Discogs (personal token) for music and DVD covers; Fanart.tv album covers, CD art and artist backgrounds; TheTVDB posters; TMDB and Fanart.tv keys can now be set in Music Player too. The best sources come first.
- The Videos grid fades at the top and bottom like the music library, and covers are shown whole (square tiles in Music Player).
- **DVDs now open as DVDs:** VLC's DVD reader (libdvdnav / libdvdread) is GPL and is not in the `VideoLAN.LibVLC.Windows` package, so every DVD folder and DVD .iso failed or played as one raw file. The app now also uses `VideoLAN.LibVLC.Windows.GPL`, which adds it. Because of that the app's builds are covered by the GPL.
- DVD addresses use `dvd:///` (three slashes); trace.log records how each disc was opened, and vlc-log.txt has everything VLC said when one fails.
- **DVDs start in their own menu, like a DVD player or Kodi:** the menu is shown in VLC's picture inside the app's window, so its buttons can be clicked with the mouse, or chosen with the arrows and A. When the movie starts, the app takes the picture back at the same point (with the audio and subtitles chosen in the menu) and every control works. *When a disc starts* also offers Kodi's *simplified menu* (choose a part) and *play the main movie*.
- The Videos screen uses the same buttons as the music library: X video options, View / O view options, search, LB / RB tabs, Y Now Playing. The video options are split into *Information…*, *Edit…* and *Organize…* sub-menus with *‹ Back*. The Groups, Continue and Artists tabs are gone from Music Player (*Group by artist* and *Sort by* are in the view options).
- **Select several** videos and change them together: artist, category, join, watched, refresh, remove.
- Anime and East-Asian titles: AniList and MyAnimeList (Jikan), with seasons followed as sequels and episode numbers counted from the start of a show, plus TMDB and Wikipedia searched in Japanese, Korean or Chinese when the title is written that way. Names like `[Group] Show - 05`, `第5話`, `5화` and full-width characters are understood, and titles can be shown in their own language.


## 1.0.0

Add-on manager (Settings → Add-ons): install themes, sound packs, icon packs and plugins from .zip / folder / drag-and-drop; use, delete or hide them. **Plugin system** (`plugin.json` manifests adding actions to track / album / artist / Now Playing menus) with a bundled *YouTube music video* plugin; Now Playing options menu (Options button / right-click the cover). See docs/addons.md and docs/writing-plugins.md.

Video fix for YouTube error 153 (the player is now hosted on a virtual https page and driven through the YouTube player API); per-item plugin toggles; optional video button on Now Playing; custom video search text; short menu text option.

In-app video playback for plugins (`video` / `webview` actions, WebView2): the YouTube plugin now plays the music video inside the player.

Mouse support everywhere (hover select, right-click, back button, on-screen Back/Menu button, draggable bars, click-to-seek lyrics, hiding pointer) — see docs/controls.md.

Late additions: sparkle styles **bokeh**, **tiny stars** and **fairy dust** (theme `effects.sparkleStyle`, overridable in Settings → Animation & effects); a **thin line** visualizer shape (open stroke, no fill or base); the visualizer now draws *behind* the cover art and all UI; new themes *Fairy Dust*, *Bokeh Night*, *Starfield* and *Aurora Glow*.

First release.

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

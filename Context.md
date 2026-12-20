# Context.md — where the project stands

Updated with every delivery. The rules are in `CLAUDE.md`.

## Versions

- PC (Lyra & Atlas): **2.70.0**; Android **2.7.0** (versionCode 25). Android mockups: Design canvas https://claude.ai/artifact/RUTJbuowCWLZodZYwRNEyp (A cover first, B shelf + bottom tabs, C light cards). UI rules in CLAUDE.md. Batch 10 done (Open with: MainWindow.OpenWith.cs + installer registry; quick search: Core/QuickSearch.cs, Controls/QuickSearchWindow.cs, MainWindow.QuickSearch.cs, GlobalHotkey ids; ColorScape.cs; phone lyrics-save; Android Pal light/dark, prefs.layout "mini", LyricsEditor.kt). Waiting: the user's direction for the Android redesign (#69).
- Romanized lyrics (batch 9, 2.33): Core/LyricsRoman.cs (On/Only/Scale/Version, song.romanized.lrc sidecar, Romanized(), SaveSidecar); Romanizer.TryGetLine allows Latin words; TV LyricsView marks roman runs (RomanMark) so karaoke counts only word runs.
- Android (Lyra Remote): **2.5.4** (versionCode 22).

## Recent work

- 2.20–2.20.3: the app's own audio output (WASAPI shared/exclusive, ASIO, DirectSound, WaveOut). VLC 3's memory output
  only gives 16-bit samples ("S16N"); reading them as floats crashed the app.
- 2.21: rebrand to Lyra / Atlas (icons, exe names, installer); ASIO "find the best settings".
- 2.22–2.25: desktop keyboard and letter bar, mode shortcuts one-way, mini video library in columns, genres and
  sub-genres, works list, romanized lyrics (lines), bright/light control panel, chapter renaming, cover beside the tag
  editor, love from the left panel.
- 2.26: drag-and-drop music into the new-music folder, cover sizes in the review, MusicBrainz booklets, soundtrack
  folders by kind › title › album, the desktop *More* settings tab, the cover picker that only applies on "Use".
- 2.26.1: ImageSharp 4.1.4 (security fixes) — it needs a license key to build, so 2.27.0 removed it (WIC instead).
- 2.27.0 (batch 6): CLAUDE.md / Context.md, left panel toggle, loved albums, open album cover/genre options, cover at full
  size, searchable genre picker, chapter menu (right click renames), desktop messages toggle, queue heart, booklets
  without a release id, mini video library 2×2. Android 2.5.2: queue heart, Exit in the menu, romanized artists.
- 2.27.0 fix: the open album crashed (its title added to two parents). ImageSharp removed (license key needed to build).
- 2.28.0 (batch 7): pre-blurred desktop background, faster frosted menus, video options beside the chapters, hidden
  disc chapter jumps, discs from the mini player start at the movie, mode shortcuts everywhere, no flash on mode
  switch, romanized lyrics redrawn in batches, mini particles, stray album files carried, memory (480 px wall covers,
  compaction, trim when unseen). Android 2.5.3: faster tab switching.
- 2.28.1: album heart after the stars, organize from the desktop, review for dropped music (+ move into place),
  lyrics seek jumps, black mode fades in the light look, control panel during videos (cover, volume, chapter name,
  volume always out), disc picture re-lent after the hand-over, scroll bar positions, mini video cards.
  Android 2.5.4: build fix (@Composable on the wrong function).
- 2.28.2: "move music back" (moves-history.json in the library folder; or from a library backup's tracks.json,
  matched by album artist/album/disc/track/title/length). Item #3 of the 2026-12-08 evening list meant this, not
  "move into place".
- 2.29.0: booklet refresh, keyboard in the open album's songs, fewer track refreshes + "slow:" trace lines, exact
  scroll bar placement, multi-select albums, playlists in the side panel, automatic playlists, letter bars by
  romanization, mini lyrics size and blur, romanized lyrics in the phone API.
- 2.30.0: playlist song editing, unrated stars take no room, keyboard follows a click (Esc/Up closes), secondary
  genres (comma), romanization editable in the desktop, list/category fades, mini 16:9 tabs and peek fades.
- Batch 8 done in 2.32.0 (#10 taskbar card MainWindow.TaskbarCard.cs, #14 PosterGrid.CursorFrame, #16 Core/GenreInfo.cs,
  #21 DesktopWindow PanelsFollowMouse, #30 IScreenHost.EqualizerItems, #34 MainWindow.MiniMusicVideo.cs lends the
  WebView2CompositionControl, #48 MainWindow.Mini Tidy/MiniSettingsOrder, #87 DesktopSettings morePage). (#13/#15 done in 2.23; #23 and #51 in 2.30; #49 in 2.31.)
- 2.31.0: stars width NaN crash fixed, busy-file retries, playlist drag/animations, bans (engine skips), genre
  separators and first-only toggle, readable album card, mini fades (absolute mask) and filled 16:9 cards.

## Queue (the person's numbered list of 2026-12-08)

- **Batch 6 — done in 2.27.0:** CLAUDE.md, Context.md; #2 no Windows tooltip on album hover, #7 queue
  love button always visible, #12 searchable "put under" list, #17 merging into an existing genre, #18 genre in place of
  rating, #19 hide the open album's cover, #20 hide the left panel, #22 less gap above the search, #25 mini video fades
  only when needed, #29 chapter renaming by right click / menu placement, #32 love albums, #38 hide toasts in desktop,
  #42 double click a cover to view it, #50 mini video library 2×2 with info under, #62 Android favorite in the queue,
  #68 Android romanized artists, #71 Android exit in the main menu, #86 booklets search the release.
- **Batch 7 — done in 2.28.0:** #5 blurred cover slow, #11 highlight not following the track, #24 flashes when
  switching modes, #26 DVD from mini black, #27/#28 DVD chapter jumps, #31 menus slow, #33 stray files after moving,
  #35 equalizer slow, #36/#39 lyrics flashing and jumping, #41 mode shortcuts sometimes ignored, #47 mini particles,
  #63 Android tabs slow, #73 memory.
- **Batch 8 — medium features:** #6 multi-select album editing, #8 playlists in the panel, #9 auto playlists, #10
  taskbar preview card, #13/#15 genre chains, #14/#23 animations, #16 genre descriptions, #21 side panels on hover, #30
  equalizer in TV/mini, #34 music videos in mini, #37 romanized data in the API, #40 letter bar scripts, #45/#46/#48/#49
  mini lyrics size, blur, settings, cycling, #51 romanized artist tag, #87 More tab submenus.
- **Batch 9 — romanized lyrics everywhere:** #44 #53 #55 #56 #57 #58 #61.
- **Batch 10 — big features and docs:** #4 open with Lyra from Explorer, #59 floating quick search, #66 album color
  backgrounds, #64/#69/#70 Android themes, redesign, lyrics editing, #78 README and GitHub docs.
- **Later:** renaming the options to read simply and professionally; the media server and Spotify plugins (Soulseek: started in 2.37, plugins/soulseek, its own .lyraplugin);
  Deluge (waiting for the person's app); a presentation of the app.

## Decisions

- No rewrite in Rust: the app depends on WPF, LibVLC, NAudio and TagLib; memory use is to be fixed where it is.
- Internal names (namespaces, AppData folders, the plugin's dll) stay; only the visible names changed.

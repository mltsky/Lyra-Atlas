---
title: Videos, DVDs and Atlas
---
# Videos: Lyra and Atlas

There are two apps, built from the same code and with the same interface (themes, sound packs, icon packs, settings, controller remapping, on-screen keyboard):

| | **Lyra** (`Lyra.exe`) | **Atlas** (`Atlas.exe`) |
|---|---|---|
| For | Music (MusicBee) and music videos | Movies, TV shows and anime |
| Videos | Main menu → *Videos*: music videos, live performances, DVDs | The home screen |
| Folder categories | Music videos · Live performances · DVDs and concert films | Movies · TV shows · Anime · Mixed |
| Information from | `.nfo` files, the linked song's cover, TheAudioDB | `.nfo` files, TMDB, OMDb, TVmaze, AniList, MyAnimeList, Wikipedia, Fanart.tv |
| Settings and library | `%AppData%\HtpcPlayer` (videos in `Videos\`) | `%AppData%\HtpcMovies` (videos in `Videos\`) |

Each app has its own library, so movies do not show up in the music player and music videos do not show up in Atlas. Atlas has no MusicBee connection, Now Playing screen or mini player. Its main menu has *Library*, *Settings* and *Exit*, and **Back** on the library opens that menu.

Both apps play videos the same way: inside the app, with the VLC engine. In Lyra a video and music never play together: the video replaces the music as what is playing (the music stops), and starting music closes the video.

## Folders and categories

When you add a folder (*View options → Folders and library… → Add a video folder*), you choose what it holds. Each choice changes how file names are read and where information is looked up.

**Lyra**

- *Music videos*: names like `Artist - Title (Official Video)` are read as artist and title. Words like "Official", "MV", "4K" and "Lyric video" are ignored. If the name has no artist, the folder name is used (`Artist\Title.mp4`).
- *Live performances*: concerts, TV performances and festival sets, read the same way.
- *DVDs and concert films*: VIDEO_TS folders, Blu-ray folders, `.iso` images and normal files. Discs in the drive appear here too.

**Atlas**

- *Movies*: every video is a movie.
- *TV shows*: `Show S01E02`, `Show 1x02`, `Show/Season 1/02`, `Show - 05`, `第2話` / `第2集` / `2화`.
- *Anime*: `[Group] Show - 05 (1080p) [ABCD1234]`, `Show S2 - 05`, `Show 2nd Season - 05v2`, `Show 第05話`. Files with no episode number are anime movies.
- *Mixed*: episodes are recognized by their names, and everything else is treated as a movie.

To change what a folder holds, go to *View options → Folders and library… → Video folders → (folder) → What this folder holds*. The folder is read again. To move a single video to another category, use *Video options → Organize… → Category…*. Your choice overrides the folder's, and *Same as its folder* undoes it.

In Atlas, *Video options → Organize… → Your groups…* puts videos in groups you name yourself (Kids, Favorites...). Lyra has no groups: use categories, sets and *Group by artist* instead.

## Music videos and songs (Lyra)

A music video, live performance or DVD can be **linked to songs** in your MusicBee library:

- **By hand:** *Video options → Organize… → Link to a song…* searches your music library (artist, title or album) and you pick the song. *Remove a linked song…* undoes a link.
- **Automatically:** after every scan, and from *View options → Folders and library… → Link videos to songs automatically*, videos whose artist and title match a song are linked. Text in parentheses, such as "(Live at Wembley)", is ignored when matching.
- **While a song plays:** its Now Playing options (Select / O) start with *▶ Music video: …*, *▶ Live performance: …* or *▶ DVD: …* for every video linked to it.
- **Posters:** a linked song's album cover becomes the video's poster when there is no other picture.

## Anime and Japanese, Korean and Chinese titles (Atlas)

- **AniList** (no key) finds anime by its English, romaji or Japanese title. It provides the poster, banner, plot, score and genres. Seasons are separate entries on AniList, so *Season 2* is found by following the first season's sequels. Episode numbers counted from the start of a show also work: episode 30 of a show with a 24-episode first season becomes season 2, episode 6.
- **MyAnimeList** (through Jikan, no key) provides episode titles, in English and Japanese.
- **TMDB** is searched in Japanese, Korean or Chinese when a title is written in that script. Results are also matched against TMDB's original titles.
- **Wikipedia** is tried in Japanese, Korean or Chinese (ja / ko / zh) with the native title before the English one.
- If TMDB doesn't know a Japanese movie, AniList is tried in case it's an anime film.
- Full-width characters (`ＡＢＣ１２３`) and the brackets `【】「」『』《》` in file names are cleaned up.
- **Titles** (*Settings → Videos → Information*, or *View options*) chooses how titles show, like the romanized names of the music player:
  - *Translated*: *Attack on Titan*.
  - *In their own language*: 進撃の巨人.
  - *Original (translated)*: 進撃の巨人 (Attack on Titan).
  - *Translated (original)*: Attack on Titan (進撃の巨人).

  With one title showing, the other one appears in the details. Titles with no other version (or the same in both) show once.
- **Fix the match** (*Video options → Edit…*) searches AniList as well as TMDB, OMDb, TVmaze and Wikipedia, and shows each result's original title.

## Buttons on the Videos screen

They work like the music library:

| Button | Keyboard | Does |
|---|---|---|
| A | Enter | Play, or open a set, artist or folder |
| X | T | **Video options** for the video under the cursor |
| Back / Select (View) | O | **View options**: search, sort, group by artist, view, hide watched, select several; *Library and settings…* |
| Left stick click | Ctrl+F / F7 | Search the videos |
| LB / RB | PageUp / PageDown | Previous / next tab |
| Y | L | Now Playing (Lyra) |
| B | Esc | Clears the search first, then goes back |

**Video options** are in sub-menus, each with *‹ Back* at the end:

- At the top: *Play* / *Resume*, *Start over*, *Show the disc's menu*, *Choose a part*, *Watched*.
- *Information…*: plot, artist, linked songs, cast, file.
- *Edit…*: title, artist, cover, backdrop, *Fix the match*, *Get the information again*.
- *Organize…*: category, join with another video, take out of a set, link or unlink songs (and groups in Atlas).
- *Select several…*, *Open the folder*, *Remove from the library*.

**Select several:** after *Select several…* (in either menu), A marks or unmarks videos (✓). The options button then opens a menu for all of them: change the artist, change the category, join them into one entry, mark watched or unwatched, get the information again, remove, pick all, pick none. B finishes.

## Playing in the background

Back while a video plays leaves it playing (*Video settings → Back while a video plays*; Stop, or the Delete key, always ends it). The music keeps its own Now Playing; the video waits behind it:

- **Now Playing opens the video player again** (Y, the Now Playing button or the main menu), full screen, where it was. Choosing the same video again in Videos does too.
- **The mini player becomes a small floating video:** its window takes the video's own shape and shows only the picture, without the header or the card. Drag the picture to move it. The title, progress and buttons fade in over the picture while the mouse is on it, or for a moment after a button. Buttons at the top go back to the mini player's menu, close the mini player, or go full screen.
- Details of the mini player's video page: the *Video* page has the picture in a frame that follows the theme, the title, the progress (click to jump) and the buttons for previous/next chapter, play/pause and full screen. A or a click pauses, ◀ ▶ jump 10 s, ▲ ▼ change the volume, LB / RB change chapter, the options button or a double-click goes full screen, and **B goes back to the mini player's menu**, where *Video* opens it again. Sending the video to the mini player from the player's menu opens this page directly.
- While the video is in the background, play/pause and the volume keys still work on it.

**While a video plays, the whole theme follows it, like a song:**
- The accent colors come from its cover.
- The blurred background is its cover.
- The color gradient comes from its colors.
- With *artist photos* as the background, the video's artist's photos are used.

This applies to the main window and the mini player. When the video ends, the music's colors and background come back.

**Y / triangle** goes to the video (it's the "now playing") wherever it would have opened the music's Now Playing. It never stops the video; the Delete key on the keyboard, or *Stop*, does.

**Atlas:** *Settings → Videos → Playback → Keep playing when leaving the player* does the same: Back leaves the video playing, and *Now watching* (on the home screen and in the mini player) brings it back. In the mini player, *Now watching* plays it in the floating window, which takes the video's shape.

*Video settings → In the background* chooses between the picture and **sound only**. A disc's own menu plays with sound only in the background.

## While a video plays

Moving the mouse, or pressing a button, shows the progress bar and the **control bar**:

`⏮ Previous · −10 s · ⏯ Pause · +10 s · ⏭ Next` and on the right `🔊 Volume · CC Subtitles · ♪ Audio · ☰ Chapters · ⚙ More · ■ Stop`

- **With a controller, X goes to the control bar.** In the bar, ◀ ▶ move between buttons and A presses one. On the volume button, ▲ ▼ change the volume and A mutes. B or X leaves the bar.
- **With a mouse,** click any button, click the progress bar to jump, use the wheel over the volume button or the video to change the volume, and right-click for the full menu.
- **The button guide under the controls is the app's own**: the controller's (or keyboard's) button pictures in the chosen style, in the theme's text, where the app puts its guide (left, centre or right). Under a disc's own menu it sits on a dark, see-through strip the width of the screen that fades out at the top, over the video's blurred backdrop.
- **They look like Now Playing's buttons:** the theme's icons, the play button in its circle, the app's progress bar. The controller's choice gets an accent ring.
- **The labels on the buttons show the current state:** volume %, the subtitle track or *Off*, the audio track, and the chapter or part.

| Button | Keyboard | Does |
|---|---|---|
| A | Enter / Space | Pause / play. In a disc menu, it chooses. |
| ◀ ▶ | ← → | 10 seconds back / forward. In a disc menu, it moves. |
| ▲ ▼ | ↑ ↓ | Volume. In a disc menu, it moves. |
| LT / RT | Ctrl+← / Ctrl+→ | One minute back / forward |
| LB / RB | PageUp / PageDown | Previous / next chapter or part. Previous goes back to the start of the chapter first. |
| X | O / T | Control bar |
| Y | L | Keep the controls on screen |
| B | Esc | Stop. Where it stopped is saved. |

**Subtitles** (the CC button):

- *Show subtitles*: on or off. Turning them back on uses the last track.
- The video's own subtitle tracks, to pick one.
- *Load a subtitle file…*: files next to the video and in its `Subs` / `Subtitles` folders, or *Browse…* anywhere.
- Subtitle files are found by the app itself and added when the video starts: in the video's folder (`Movie.srt`, `Movie.en.srt`, `Movie.English.forced.srt`...; any subtitle file when the video is alone in its folder) and in `Subs`, `Subtitles`, `Sub` or `Legendas` folders, including `Subs\Movie\` (one folder per video, as some releases have).
- *Download subtitles (OpenSubtitles)…*: choose the language with ◀ ▶, then *Search*, or *Search in all my languages*. Results made for that exact file are marked ✓. The downloaded file is loaded straight away.
- **Subtitles need the processor to decode the video.** The app draws the picture itself, and with hardware decoding VLC draws subtitles on the graphics card's copy, which is never shown. So when a subtitle is expected (a subtitle file, a preferred subtitle language, a disc) the video is decoded by the processor, and turning subtitles on during a video restarts it at the same point in that mode (a short message says so).
- *Preferred subtitle language* can list several languages in order: `pt, en`. A video with a single subtitle track uses it.
- *Subtitle timing*: ◀ ▶ moves them 0.1 s earlier or later, and A resets.
- *Subtitle size* and *Subtitle look* (white with outline, on a dark box, or yellow). Then use *Apply size and look now*, which reopens the video at the same point.

**Audio** (the ♪ button) has the audio tracks, the volume (up to 150%), and *Audio timing* in 50 ms steps (A resets).

**More** (the ⚙ button) has:

- *Choose a part* (the disc's titles), *Parts* and *Chapters*. *Chapters › Rename the chapters…* gives chapters your own names (a concert DVD's songs, say): kept only in the library, the file is not changed; an empty name brings the chapter's own name back.
- *Subtitles* and *Audio*.
- *Go to the disc's own menu* and *Arrows control the disc menu*.
- *Speed* (0.5× to 2×), *Picture shape* (aspect ratio) and *Crop* (to fill the screen).
- *Volume*.
- *Stop*.

**The video is drawn by the app itself.** VLC is only used inside the app to read and decode the video, so no VLC window ever opens. The controls and menus over the video always work with the mouse, the keyboard and the controller. Videos larger than 1080p are scaled down to 1080p for display.

**DVD menus:** the disc's own menu works like on a DVD player: click its buttons with the mouse, or move with the arrows and press A / Enter. See *Discs and parts* below.

**When something does not play,** the error from VLC is shown on screen and saved to `vlc-log.txt` in the videos folder (`%AppData%\HtpcPlayer\Videos`). Send me that file.

**DVDs on disk:** `VIDEO_TS` folders, single `.IFO` / `.VOB` files and `.iso` images are opened with VLC's DVD reader, so titles, chapters, audio tracks, subtitles and menus all work. If a way of opening fails, or the disc hasn't started after 12 seconds, the next way is tried: the `VIDEO_TS` folder itself, then `VIDEO_TS.IFO`, then the Blu-ray reader, then plain file playback. Copies without `VIDEO_TS.IFO` (only `VTS_xx` files) are recognized too. Opening an `.IFO` or `.VOB` from *Open a file…* plays the whole DVD.

## Shows, seasons and episodes (Atlas)

- **Seasons:** a show opens on its seasons (*Settings → Videos → TV shows and anime → Show the seasons*: *When there are several*, *Always*, even with one season, or *Never*). A season's options: its cover and its name.
- **Extras and OVAs:** OVAs, OADs, specials, openings (NCOP), endings (NCED), PVs and extras are recognized by their names, or by their folders (`Extras`, `OVA`, `Specials`, `SPs`, `Bonus`...). They are not counted as episodes: each season has an *Extras* entry with its own, and the show has *OVAs and specials* for those of no season. The search still finds them.
- **Episode numbers** inside a show or season: 1x01, *Episode 1 - Title*, E01, EP1 or 1.
- **Options named for what they are:** the options button opens *Film options*, *Episode options*, *Show options*, *Anime options*, *Season options*, *Collection options*... Each has the same submenus:
  - *Title*: the title and the translated title (for a show, its names; for a season, its name).
  - *Pictures*: cover and backdrop.
  - *Information*: download it again, fix the match, delete it, category.
  - *Organize*: watched, favorites, select several, open the folder, organize the files, remove from the library.
- **Title and translated title:** the title is the name in its own language (進撃の巨人), the translated title is the name in yours (Attack on Titan). A show's names are edited on the show itself and apply to all its episodes; downloads keep what you typed.
- **Join two shows:** *Show options › Organize › Join with another show…* makes two shows one (the same show in two folders, or named two ways, like 저스티스 and Justice). Shows with the same name are marked ★ and listed first. It is kept after a rescan; *Separate the joined shows* undoes it.
- **The same options for groups:** shows, seasons, collections, groups and sets can be marked watched, added to favorites, given a category, have their information downloaded again or deleted, have their files organized, or be removed from the library, all at once.

## Favorites, watched marks and covers

- **A TV show's or anime's cover and backdrop:** on the show's tile, options › *Choose a cover…* or *Choose a backdrop…*: search the sites, use a picture file, or take one of its episodes' pictures. Downloads never replace a picture chosen here; *Remove the picture* goes back to an episode's.

- **Size of the covers:** *View options › Size of the covers*: eight sizes, from tiny to huge.
- **Full information:** the information under the posters has a fixed size (the posters never move); **Y / triangle** opens the full information of the poster under the cursor (the whole story, cast, director, collection, file). B, A or Y closes it, ▲ ▼ scroll.
- **Titles** show as *title · other name · year* (幻の光 · Maborosi · 1995), the other name smaller and thinner, the year as small and bolder. *Titles* in the settings decides which name comes first.
- **The year in the searches:** the searches offered for a cover, a backdrop or *Fix the match* start with "Title 2015". *Settings › Videos › Information › The year in the searches* off: just the title.
- **Pictures kept in the library:** pictures that live elsewhere (a poster.jpg next to the video, one chosen from a folder) are copied into the library's own pictures folder, and the library uses the copy: they stay when the drive is unplugged or the folder renamed.
- **Favorites:** the favorite button (the same one as for songs) puts the video under the cursor, or the picked ones, in the favorites; so does *Add to favorites* in the video's options or in the player's *More* menu. Favorites have a ♥ on their cover. *View options → Only favorites (♥)* shows only them.
- **Atlas has a Favorites tab** (after Continue): the favorite films and videos, then the shows with a favorite episode. The home screen has a *Favorites* button too.
- **Watched marks:** *View options → Watched marks (✓)* hides or shows the ✓ on watched videos. *Hide watched* still hides the videos themselves.
- **Videos without a cover get a frame of the video** (*Video settings → Picture sources → Videos without a cover*). The picture comes from a fifth of the way in. A real cover found later replaces it.
- **Choose a cover… → A frame of the video** takes one by hand (where you stopped, if you stopped somewhere). In the player, *More → Use this frame as the cover / as the backdrop* uses the picture on screen.
- **Choose a backdrop… → The artist's background picture** uses the picture the music player shows for the video's artist.
- Counting an artist's DVDs, live shows and music videos, a set of videos joined into one entry counts as one.
- **Automatic picture shape** keeps the video's own shape from its information. The first frames no longer change it (DVDs' wide pixels included).

## The order inside a collection or a set

A collection (a film series, from TMDB or `.nfo` files) and a set (videos joined into one entry) are normally in order of year.

To choose the order yourself:

1. Open the collection or set.
2. On a video, press options and choose *Change the order…*.
3. Move it with the arrows.
4. Press A (or Back) to put it down.

A collection's own options (on its tile) have *Change the order of its videos…*, which opens it and picks up its first video. *Back to the usual order* removes the order you chose.

## Atlas' home screen

Atlas opens on its own home screen:

- A film's backdrop fills the screen, with its title, details and story.
- Below it is a row of destinations: the library's categories, search, settings and exit.
- Below that are shelves of posters: Continue watching, Recently added and Not watched yet (Favorites is a button).

**Settings › Home screen** changes it:

- *Show the app's name*: the name at the top left.
- *Shelves*: *Standard*, or *Bold* (bigger posters with their titles under them, on a dark panel, with a bigger shelf name).
- *Chosen button*: a *Solid color*, or *See-through* (a tint of the accent color with a bright edge).
- *Buttons*: each one can be turned off (Settings always stays). Category buttons with nothing to show stay hidden anyway.

All the buttons always fit on the screen: when there are many, the row gets smaller.

*Settings › Home screen › What the information shows* turns each piece of the film's information on or off (year, category, length, rating, genres, director, where you stopped, story...). The library's details follow the same choice (*View options › What the information shows*).

How to move around it:

| Button | What it does |
|---|---|
| Up | Back to the buttons, from any shelf. |
| Down | From the buttons to the shelves, then the next shelf. |
| LB / RB | Switch shelves. |
| A | Plays the poster, or opens the destination. |
| Options | The video's menu. |
| Y | Opens the library. |

Settings › General › *Start screen* chooses whether Atlas opens on Home or the Library.

**The library's tabs** can be turned off one by one: *Settings → Videos → Library tabs* (also in the library's *Video settings*). One always stays on. A tab turned off there but opened from the home screen still opens.

## Artists

On an artist's tile (with the videos grouped by artist), the options button (*Artist options*) has:
- *Artist picture…*: a search of the picture sites (TheAudioDB, Deezer, Apple Music, Fanart.tv, Discogs, Wikipedia, Kpop Wiki, J-Pop Wiki, generasia), a picture file, the music library's photo of the artist, one of its videos' covers, or *Automatic*.
- *Romanization…*: changes how the name is romanized, the same setting as the music library's. *Edit → Romanization of the artist…* does it from a video.

In long menus (the artist lists, *The cover of another video…*), **LB / RB** (Page Up / Page Down) jump to the previous / next letter.

*Edit… → Change the artist* can type a name, **pick one from the music library's artists**, or pick one already used by the videos. The lists can be searched. Names in Japanese, Korean, Chinese, Russian... show their romanization next to them, like the music library's artist tab ("宇多田ヒカル · Utada Hikaru"); the tiles, the artist pages and the search do too.

## Organize the files

*Organize… → Organize the files…* (one video), *Select several → Organize the files…*, or *Library and settings… → Organize the files…* (everything) moves the videos into folders made from their information:

- By default `category\artist\release`, for example `Music videos\宇多田ヒカル (Utada Hikaru)\First Love (1999)`. The artist has its romanization in brackets when it has one. *Folders* changes the pattern, using `{category}`, `{artist}`, `{release}`, `{title}` and `{year}`. TV episodes go into `TV shows\Show\Season 01`.
- *Where*:
  - *Each one's library folder*: videos stay on their drive and folder.
  - *The same folder on each drive*: for example `Music\Concerts`, so a video on K: goes to `K:\Music\Concerts\...` and one on D: to `D:\Music\Concerts\...`.
  - *One folder for all*.
- **Before anything moves**, the library is backed up along with the list of every file's old place. *Library and settings → Backups of the library → Move the files back* undoes it.
- Subtitles, `.nfo` files and pictures named after the video go with it. A DVD or Blu-ray folder moves as a whole. A folder left empty is removed.
- Nothing moves until *Move N videos*. The list shows where the first few will go.
- The library follows the files at once, so nothing has to be found again.

## The information next to the videos

Each video's information is also saved in a **hidden file named after it**, for example `.First Love (1999).htpc.json` next to `First Love (1999).mkv`, or inside a DVD folder. When a video is moved or renamed, or the library is started again, the scan reads that file back. The title, artist, category, information, pictures, watched mark, favorite and resume point all come back. *Video settings → Information → Save the information next to the videos* turns it off.

## Import from Kodi

*Library and settings… → Import from Kodi…* brings in Kodi's video library. The library is always backed up first.

- **Update the library with Kodi's:** reads Kodi's database on this PC (`MyVideos*.db` in Kodi's `userdata`, installed, portable or Store version).
  - Kodi's folders become library folders and are scanned.
  - Every video Kodi knows (matched by its file) takes Kodi's title, plot, year, rating, genres, director, collection, artist, show/season/episode, watched mark, play count and resume point.
  - Pictures come from Kodi's own cached copies (`userdata\Thumbnails`), the local files, or their web addresses.
  - Those videos are locked, so a later search doesn't overwrite them.
- **Replace the library with Kodi's:** empties the library and its folders, then builds it again from Kodi's.
- **Use a Kodi database file…** works with a database from another PC.
- **Use a Kodi library export (videodb.xml)…** works with Kodi's *Settings → Media → Library → Export library* (single file).
- **Backups of the library…** lists the backups (made before every import, before putting one back, or by hand) and puts one back.

## Keys for the information sites

Set these in *Settings → Videos* (or *View options → Library and settings… → Video settings…*), page by page:

- TMDB (themoviedb.org → *Settings → API*): free.
- OMDb (omdbapi.com): free; provides IMDb ratings.
- Fanart.tv: free.
- OpenSubtitles: free; needed for subtitle downloads. It is **opensubtitles.com**, the new site (the old opensubtitles.org has no API keys any more, and its accounts are separate). Sign in on opensubtitles.com, open *API consumers*, create a *New consumer* and copy its API key. The user name and password are optional (they raise the daily download limit).
- TheAudioDB: `123` is the free public key and is filled in by default.

AniList, MyAnimeList, TVmaze, Wikipedia and IMDb need no key. IMDb gives a film's IMDb id, year and poster (and appears in *Fix the match* and as a picture source); its rating and plot come through OMDb.

**Search with translated names** (*Information*): a name like 幻之光 (Maborosi), in the file or its folder, is looked up by the part in brackets; a show by the name the sites gave it. *Fix the match* offers the translated name, the original one and the folder's.

**The keys are shared by both apps.** They are kept in `%AppData%\HtpcShared\keys.json` as well, so a key typed in Lyra works in Atlas and the other way round (each app picks up the other's changes when it opens).

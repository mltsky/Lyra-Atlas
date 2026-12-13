# Tags and files

Lyra can tidy your music the way an Mp3tag routine would. It can:

- remove the tags you don't want;
- fix the usual mess (years, underscores, "Feat");
- look albums up on **MusicBrainz**;
- rename and move files into folders from a pattern;
- watch a **new music folder** (your Soulseek or other download folder) and do all of this by itself.

These tools work with Lyra's own library (the standalone mode). In the MusicBee mode they say so and do nothing; use MusicBee's own tools there.

Settings are in **Settings › Tags and files**. The tools for a song, album, artist or disc are in the library's options menu (Y / right click), under **Tags and files**:

| In the menu | What it does |
| --- | --- |
| **Look up on MusicBrainz…** | Finds the album and fills in its tags (shown first, or applied by itself: see below) |
| **Clean the tags** | Removes the unwanted tags and applies the tidy-ups |
| **Rename and move into place…** | Shows where the files will go, then moves them (or copies them) |
| **Find lyrics…** / **Share its lyrics on LRCLIB…** | See [Lyrics download](#lyrics-download) |
| **Open the file's folder** | Windows Explorer with the song (an album's first song) selected, or the app's own file browser (*Settings › Tags and files › Open folders in*). In the app's browser, picking a song plays it and any other file opens in its Windows program |

Tag changes made by *Clean the tags* (the tidy-ups) and by MusicBrainz are backed up like the tag editor's. **Undo the last edit** in the tag editor brings them back. Removed fields are not backed up.

## Categories

*Settings › Tags and files › Categories*

The library has three categories: **Modern** (everything, by default), **Classical** and **Soundtracks**. Each shows its own songs. LT / RT switch category, and the line under the tabs shows which one you're in. Search looks only in the category shown.

The category switch sits above the tabs (LT · Modern · Classical · Soundtracks · RT), with the one shown in its color.

| | Tabs |
| --- | --- |
| Modern | Artists, Albums, Tracks, Playlists, Favorites |
| Classical | Composers (composer, else album artist), Works (work, else album), Performers (conductor, else album artist), Albums, Tracks, Favorites |
| Soundtracks | Franchises (franchise, else the game, movie or show, else album artist), Games, Movies, Shows & anime, Albums, Composers, Tracks |

Each tab keeps its own view (cards, grid, list, names only, works by form, shelves), size, pictures and sort, in each category. The pages under a tab (a composer's, a work's) keep theirs too. Until you change a tab, it uses the general setting. *View options › Reset this tab's view* goes back to it.

Tabs can be turned off for each category (*Settings › Appearance › Library › Tabs…*). Classical's Tracks tab and Soundtracks' Composers tab are off at first. The count of what is shown, and the search for the mouse, are at the top right.

**Classical**

- **Every song belongs to a work:**
  - its `WORK` tag;
  - else read from its title (`Symphony No. 5 in C minor, Op. 67: I. Allegro con brio` → the work, movement I `Allegro con brio`);
  - else, when the title is only a movement (`I. Allegro`), its album's work;
  - else the song is a work of its own.

  What is read from titles is only shown. *Write the works read from the titles into the tags…* (composer or work options) saves it.

- **Composers** are cards: picture, name, years and period ("1770–1827 · Classical"), and "38 works · 61 recordings".
  - Their years come from MusicBrainz, looked up once (`composers.json`). Composer options › *Composer's years…* sets them by hand.
  - The period buttons under the tabs filter them: ↑ from the top of the list reaches them, ← → choose, A presses. They are also in the view options.
- **A composer's page** lists the works under their form (Symphonies, Concertos, Chamber music, Piano works…). Each work shows its catalogue number, when it was composed, its movements, its recordings and their covers.
- **A work's page:**
  - At the top: its title, composer, when it was composed, its form, catalogue number and key, and a few lines from Wikipedia.
  - Then: its recordings as cards (conductor, orchestra, year), with the chosen recording's movements under them (I, II, III…, with their names).
  - LB / RB or ← → change the recording, and ↑ reaches the cards.
- **Works' details** (*Work details*, on): when composed, catalogue number, key, first performance and a description.
  - They come from MusicBrainz, Wikidata and Wikipedia (in the app's language when it has the article), looked up once (`works.json`). The catalogue number and key are also read from the title.
  - Work options › *The work's details…* changes them by hand; what you type is kept.
- **Works tab:** works grouped by composer (or by form when sorted by form), and sorted by composer, title, year composed, form or number of recordings.

**Soundtracks**

How it fits together:

- **Songs that look like soundtracks are in the category by themselves**: the release type Soundtrack, a genre like Soundtrack, OST, Video Game Music or Anime, or an album named "… Original Soundtrack", "OST", "Music from the Motion Picture…" (*Find soundtracks*, on). A folder or a CATEGORY tag still wins.
- **Each soundtrack album is looked up online by its name** (*Look up soundtracks*, on). "Final Fantasy VII Original Soundtrack" is searched as "Final Fantasy VII", once per album:
  - **Games:** SteamGridDB (covers and heroes), IGDB (what Playnite uses), the LaunchBox Games Database, ScreenScraper, RAWG, Steam's store, GameTDB.
  - **Movies:** TMDB, Fanart.tv, TheTVDB, OMDb, iTunes, IMDb (Atlas's sources).
  - **TV shows:** TMDB, TheTVDB, Fanart.tv, TVmaze, OMDb, iTunes, IMDb.
  - **Anime:** AniList, MyAnimeList (through Jikan), TheTVDB, TMDB, Fanart.tv.
  - **Wikipedia and Wikidata** fill what is missing, above all the franchise.

  Each list is in an order you choose, and each site can be turned off (*Settings › Tags and files › Soundtrack sources*). The first site that knows the title says what it is. For pictures, a site higher up wins: by default SteamGridDB's covers come before IGDB's. A site that needs a key, or LaunchBox before its database is downloaded, is skipped. IGN is not one of them, because it has no public API (like Rate Your Music, it is not scraped).

  The result is the game, movie or show, its year, studio, description, cover, background and franchise. The franchise gets its own description, year ("since 1987"), cover and background: from IGDB's franchises and collections (the art of its best-known game), TMDB's collections, and Wikipedia. When it picked the wrong one, *Find the right game…* lets you choose (below).
- **Where it is kept** (*Keep details in*):
  - **Album folders** (the default): a `soundtrack.json` beside the songs, with its art (`soundtrack-cover.jpg`, `soundtrack-background.jpg`, `franchise-cover.jpg`, `franchise-background.jpg`). The tags are not touched. The player reads these files back first (on another computer too, or after a reinstall), and other programs can read or import them: the format is in [Soundtrack files](soundtrack-files.md).
  - **This app only:** nothing is written next to your music.
  - **Song tags:** written into FRANCHISE, SOUNDTRACK FOR and SOUNDTRACK TYPE as soon as it is found (year, studio and description have no tag, so they stay in the app).
- *Write the details into the tags…* (album options › Tags) writes the details into the songs' tags when you want them there as well.
- **The album's (title's, franchise's) options**, in this order:
  - **It's a** Game, Movie, TV series or Anime (← →).
  - **Find the right game… / movie… / show… / anime…** (a franchise: *Find the right franchise…*): like the Atlas's *Fix the match*. Choose *Search: (its name)*, the name taken from the album, or *Search for something else…*; *Look among* switches between games, movies, shows and anime. Every site of that kind that is set up is searched (IGDB, RAWG, Steam, LaunchBox, TMDB, TVmaze, AniList and the others, plus Wikipedia), and the results are listed with their year and site; a line under the list says more about the one chosen (platforms, what it is about). The one you pick gives the details and pictures, kept as changed by hand for every album of that title. For a franchise, the results are Wikipedia's articles, IGDB's franchises and series, and TMDB's collections. *Let it pick the closest by itself* is the old automatic search.
  - **Edit details…**: franchise, *Not part of a franchise*, soundtrack for, what it is, and (in the folders or the app) year, studio and description.
  - **Change pictures…** (a franchise: *Change franchise pictures…*), below.
  - A franchise also has **Not a franchise…**: after asking, every title in it stands on its own.
- **Not part of a franchise** (*Edit details…*): the title stands on its own. Its FRANCHISE tag is ignored (with *the song tags*, it is emptied), and no lookup gives it one again, also when it is looked up again. Turned off, the franchise in the tags comes back.
- **Changing the pictures** (*Change pictures…*):
  - **Pick a cover… / Pick a background…** opens a gallery of every picture the sources of its kind have, in their order. That means IGDB's covers, artworks and screenshots, SteamGridDB's grids and heroes, LaunchBox's box fronts and fanart, ScreenScraper's boxes and fanart, RAWG's and Steam's backgrounds and screenshots, GameTDB's console covers, TMDB's posters and backdrops, TheTVDB's artworks, Fanart.tv's, and so on. The one you pick is kept for every album of that title and written into their folders. The options button searches other words, switches to the other picture, or opens the list of sources.
  - **Download both again from…** lists the sites of its kind in their order (the first is marked *best fit*): one takes its first cover and background at once.
  - **Search with another name** changes the name the pictures are looked up with.
  - **Sites for (games) and their order…** opens the list of sites.

  A franchise has *Change franchise pictures…*, the same with IGDB (its best-known games), TMDB's collections, SteamGridDB and Wikipedia. These replace the artist picture choosers, which only know musicians.
- The three tags below win over what was found online, but not over what you change by hand.
- **What it is** (Game, Movie, TV, Anime) can be changed right in an album's or a title's options (*It's a…*, ← →). The album moves to the right tab at once. *Edit details…* also changes the franchise, the title, and (in the folders or the app) the year, studio and description. They are kept where *Keep details in* says, marked as changed by hand (with *the song tags*, in the tags and as changed by hand too, so a detail changed earlier never comes back over the new one).
- **First album's cover** (*Settings › Appearance › Library › Soundtrack pictures*) shows the albums' own covers. The pictures kept beside the songs (`soundtrack-cover.jpg`, `franchise-background.jpg`…) are never taken as an album's cover.
- **Back** from *Find the right…*, *Edit details…*, *Change pictures…*, the picture gallery and the boxes where you type goes to the menu they were opened from (the album's, the title's or the franchise's options), on the same row.
- **Franchises as shelves** (the Franchises tab's view options › *View* › *Shelves*): one row per franchise, like the mockup. On the left, what it is (GAMES · MOVIES · ANIME), its name, since when, and how many titles and albums; beside it, all its albums. ← → go through the albums (A opens one); ← past the first chooses the franchise's name (A, or a click on the name, opens the franchise). The chosen row's franchise background shows behind the list.
- **Not part of a franchise** titles are left out of the Franchises tab (they stay in Games, Movies, Shows & anime).
- **The pictures' shape** of games, shows and franchises is in the view options (*Look › Picture shape*): their own shape (the whole picture, not cut), square, poster (2:3), box (3:4), 4:3 or wide (16:9). Each tab keeps its own.

| Tag | What it is | Where it shows |
| --- | --- | --- |
| `FRANCHISE` | the series ("Final Fantasy") | the **Franchises** tab: one card per franchise, its page has a shelf per game, movie or show |
| `SOUNDTRACK FOR` | the game, movie or show ("Final Fantasy VII") | the **titles** in Games, Movies, Shows & anime (empty: the album's own name) |
| `SOUNDTRACK TYPE` | Game, Movie, TV or Anime | which of the three tabs the album is in (empty: guessed from the genre or the album's name, like "Original Game Soundtrack" or "Video Game Music") |

1. **Put the songs in the category.** Give their music folder the Soundtracks category (*Settings › Tags and files › Categories › Folder categories*), give the new music folder for soundtracks one (*New soundtracks*), or set it per album (album options › *Tags and files › Category…*).
2. **Fill in what they are**, using either of these:
   - **By hand:** album, title or franchise options › *Edit details…* (franchise, soundtrack for, type, for every song at once). The tag editor has the three fields too.
   - **From VGMdb or Discogs:**
     - for songs already in the library: album options › *Tags and files › Look up on VGMdb or Discogs…*;
     - for new music: the review's *Other sources…*.

     Pick the release, check the changes, and apply. VGMdb fills the title, track names, date, label, cover, *Soundtrack for* and *Soundtrack type*. The franchise is up to you, since VGMdb mixes games and series in one list.
3. Discogs' search needs your personal token (*Settings › Tags and files › Categories › Discogs token*: discogs.com › Settings › Developers › Generate new token). A Discogs link works without one.

- **Games, Movies, Shows & anime** list the titles: the cover, how many albums, the name, year · composer. A opens a title's albums, with its name across the top.
- **Franchises** are cards. A franchise's page shows its games, movies and shows as **shelves**: what it is, its name, year and composer, then its albums side by side (← → choose).

Every artist kind (composer, performer, franchise, artist) has *Edit the …'s tags…* in its options: all of its songs, at once, in the tag editor.

**A song's category** is its `CATEGORY` tag when it has one (track options › *Tags and files › Category…*; *By its folder* removes the tag). Otherwise it comes from where the song is:

- a music folder given a category (*Settings › Player › Music folders › a folder › Category*);
- a category's root folder;
- a category's new music folder.

The deepest of these holding the song decides. When organizing puts a song whose category comes from its folder somewhere of another category (a soundtrack under the usual root, when Soundtracks has no root folder or music folder of its own), the song keeps its category in its `CATEGORY` tag. The review writes the tag only when you chose the release's category there; otherwise the folder decides, as it is set when the release is applied.

The settings (*Tags and files › Categories*):

- **Folders**
  - **Folder categories**: the music folders, each with its category.
  - **New classical music / New soundtracks**: new music found there gets that category in the review (you can change it there).
- **In the library**
  - **Find soundtracks** (on) and **Find classical music** (off): songs go into the category by their genre, release type or album name, without a folder or tag.
  - **Tabs…**: each category's tabs, on or off (Classical's Tracks and Soundtracks' Composers and Tracks included).
- **Classical**
  - **Works from MusicBrainz** (on): see MusicBrainz below.
  - **Work details** (on): see Classical above.
  - **Discogs token**: for Discogs' search in the review.
- **Soundtracks**
  - **Look up soundtracks** (on), **Download art** (on), **Download descriptions** (on): see Soundtracks above.
  - **Keep details in**: album folders (`soundtrack.json`, the default), this app only, or the song tags.

*Tags and files › Soundtrack sources*:

- **Order and use**: *Games…*, *Movies…*, *TV shows…*, *Anime…*, *Franchises…*. Each is a list of sites: A turns one on or off, and ← → move it.
- **Game sites**:
  - **IGDB client ID** and **IGDB secret**: a free Twitch application (dev.twitch.tv).
  - **SteamGridDB key**: free (steamgriddb.com › Preferences › API).
  - **RAWG key**: free (rawg.io › API).
  - **ScreenScraper developer** and **developer password**: ScreenScraper only answers apps with developer credentials, asked for on its forum. **ScreenScraper user** and **password** (optional): your own account, for more lookups a day.
  - **LaunchBox database**: LaunchBox has no API; its whole database is one file, updated daily, which LaunchBox itself downloads. A downloads it (in the background) and keeps only the names, years and picture names; A again updates it.
  - GameTDB needs nothing: its small title lists are downloaded the first time it is used, and again after a month.
- **Movie and show sites**: **TMDB key**, **TheTVDB key** (and **PIN** for subscriber keys), **Fanart.tv key**, **OMDb key**. These are shared with Atlas and the Videos' settings: typed once, they work in both.

Each category's root folder and naming pattern are in *Tags and files › File organizing*:

- **Library root folder**: where organized music of that category goes. The default is the first music folder with that category.
- **Naming pattern**: a few ready-made ones, or your own. Defaults:
  - Classical: `$if2(%composer%,%albumartist%)\[%work%\]%album%\$num(%track%,1). %title%` (composer › work › album › `1. track`)
  - Soundtracks: `$if2(%franchise%,%albumartist%)\%album%\$num(%track%,2). %title%`

The fields, in the tag editor, the review and patterns:

| Tag | Pattern | |
| --- | --- | --- |
| `WORK` | `%work%` | the work ("Symphony No. 5 in C minor, Op. 67") |
| `SECTION` (also read: `WORKPART`) | `%section%` | a big work's part or act ("Part One", "Act II") |
| `MOVEMENTNAME`, `MOVEMENT` | `%movementname%`, `%movement%` | the movement and its number |

A work's kind comes from the genre first (Opera, Symphony, Passion, Oratorio, Cantata, Ballet, Mass, Songs…), then its
title, and names its levels: symphonies, concertos, sonatas and suites have **movements**; Passions, oratorios,
cantatas, operas and ballets have **numbers** in **parts** or **acts**; song cycles have **songs**. Without the tags,
titles are read the way taggers write them — "St Matthew Passion, BWV 244: Part One: No. 1 Chorus: Kommt…" — and a
disc named "Part One" or "Act II" names its songs' part.
| `COMPOSER`, `CONDUCTOR` | `%composer%`, `%conductor%` | |
| `FRANCHISE` | `%franchise%` | "Final Fantasy" |
| `SOUNDTRACK TYPE` | `%soundtracktype%` | Game, Movie, TV, Anime |
| `SOUNDTRACK FOR` | `%soundtrackfor%` | the game, movie or show (the album when empty) |
| `CATEGORY` | `%category%` | modern, classical, soundtracks |
| `OPUS` | | the work's catalogue number ("Op. 67", "BWV 1007") |
| `KEY` (ID3: `TKEY`) | | "C minor" |
| `COMPOSITIONDATE` | | "1804–1808" |
| `MOVEMENTTOTAL` | | how many movements the work has |
| `ORCHESTRA`, `SOLOISTS`, `CHOIR` | | who plays it |
| `ARRANGER`, `LYRICIST`, `SUBTITLE`, `COMPOSERSORT` | | |

Editing a composer, a work or a classical album at once shows the classical fields (composer, work, catalogue number, key, composed, conductor, orchestra, soloists, choir, category); soundtracks show theirs (franchise, soundtrack type and title). A work's page uses these tags first.

Organizing, cleaning and the review follow each song's category: its root folder, its pattern and (classical) its own unwanted-tags list.

## Unwanted tags

*Settings › Tags and files › Unwanted tags*

- **Tags to remove**: the list, with a tick for each field that goes. It starts with the common junk no player shows: encoder, comment, iTunes' `ITUNSMPB` / `ITUNNORM`, `COMPATIBLE_BRANDS`, `DISCID`, `CDTOC`, purchase dates, URLs… Tick or untick any of about 90 known fields. **Untick all** starts from nothing.
- **Add a field…**: type any field name (several at once, separated by `;` or `,`). It joins the list, ticked.
- **Import an Mp3tag action (.mta)…**: pick an Mp3tag action file. The fields of its **Remove fields** steps are added and ticked. For example, a "Remove junk.mta" with 80 fields brings all 80 in.
- **Remove ID3v1 tags** (on): the old tag at the end of MP3 files goes.
- **Reset to defaults**.

A field is removed from every kind of tag in the file:

- ID3v2 frames and `TXXX` user fields;
- Vorbis comments (FLAC, Ogg, Opus);
- MP4 atoms and iTunes `----` fields;
- APE and WMA tags.

Names match the way taggers write them: `ENCODED BY`, `ENCODED_BY` and `ENCODEDBY` are the same field. Two names are special: `TRACKTOTAL` and `DISCTOTAL` remove the "of" part of the numbers (`3/12` becomes `3`).

**Automatic tag cleanup** (*Settings › Tags and files*):

- **Never**;
- **New music** (the default): music from the new music folder;
- **New and edited songs**: also every song saved in the tag editor.

## Tag fixes

*Settings › Tags and files › Tag fixes*. Each one can be turned off. They apply to the title, artist, album, album artist, composer and disc name:

- **Year as 4 digits**: `2016-05-13` becomes `2016`.
- **"_" and "%20" become spaces**.
- **Feat → feat, Vs → vs, Dj → DJ, Mc → MC**.
- **Publisher becomes the label**, when there is no label (the publisher field is then emptied).
- **No double spaces**, and none at the ends.
- **Track numbers without zeros**: `03` becomes `3` (the file name still gets `03` from the pattern).
- **Release types capitalized**: `album` becomes `Album`, `ep` → `EP`, `dj-mix` → `DJ-mix`, `album; live` → `Album; Live` (Picard writes them in small letters). File names always get the capitalized form, so the field rules turn `ep` into the "EPs" folder; the library shows them capitalized too.

## Custom tags

Tags of your own: *Settings › Tags and files › Custom tags* (TV mode: add one by its name, or take one off the list) or the desktop settings' *Library* tab (names separated by commas, e.g. `LANGUAGE, VIBE`). The tag editor (both modes) shows them after the other fields and writes them: ID3 as a TXXX frame, FLAC / Ogg as a field, MP4 as an iTunes freeform box, APE and WMA as an item, all under the name typed. When the list changes, the files are read for them in the background. (Taking a name off the list leaves the files as they are.)

## Cleaning up genres

*Settings › Tags and files › Clean up genres…* (TV mode), or *Tools › Clean up genres…* (desktop mode), with either player:
- The library's genres spelled in slightly different ways are found and shown in groups: case, spaces and signs (*Hip-Hop*, *Hip Hop*, *hiphop*), "&" and "and" (*R&B*, *RnB*, *Rhythm and Blues*), plurals (*Ballad*, *Ballads*), a trailing "Music" (*Pop Music*), common short forms (*Alt Rock*, *OST*, *VGM*, *MPB*, *K-Pop*) and typos a letter or two apart in longer names (*Electronic*, *Eletronic*). Different numbers are never joined (*80s*, *90s*).
- Each group becomes one name: at first the most used one (with proper capitals). TV mode: ← → choose another of the group's names, or *leave as they are*; A types a name of your own. Desktop mode: click a name to choose it, ✎ types your own, right-click a name to leave it out, the switch skips the group.
- Desktop mode: *Join genres by hand* picks any genres (searchable) and joins them into a name you type.
- *Apply* shows how many songs change, then writes their genre tags in one job (with a backup: the tag editor's *Undo* brings them back). A song with several genres ("Rock; Pop") keeps the others; duplicates are dropped.

## File organizing

*Settings › Tags and files › File organizing*

Each category organizes its files its own way. The page has a part for **Modern**, **Classical** and **Soundtracks**. Each part has its own library root folder, naming pattern (with a preview of a sample song of that category), its own **field rules**, and (classical, soundtracks) *Organize this category…*. Soundtracks start with rules that turn the kind into a folder name: Game → Games, Movie → Movies, TV → TV Shows; use them with `%soundtracktype%` in the pattern. Moving or copying, deleting empty folders and organizing after edits are the same for every category.

- **Naming pattern**: the pattern, in Mp3tag's syntax. It offers a few ready-made patterns and any you wrote. Pick one, or choose **Write your own…**: while you type, the example for a sample song shows at the bottom of the screen. On one of your own patterns, ← / → forgets it. The default is `%albumartist%\%album%\$num(%track%,2). %title%`.
- **Pattern preview**: what the pattern makes of a sample song.
- **Field rules**: what a field turns into in file names (see [Field rules](#field-rules)).
- **Library root folder**: the root folder. By default this is the first music folder.
- **Organizing files**:
  - **Move** (the default);
  - **Copy (keep originals)**: the originals stay where they were, and the library uses the copies.
- **Delete empty folders** (on): a folder left with only pictures, playlists, `.cue`, `.log`, `.nfo`, `.sfv` or `desktop.ini` is deleted, and so are its empty parents. A music folder, the root and the new music folder are never deleted.
- **Organize after tag edits** (off): a song saved in the tag editor goes to its place by itself.
- **Organize the whole library…**: shows how many songs would move and a few of their new paths, then asks. **Cancel** comes first, so a quick A never moves anything.

### The pattern

| | |
| --- | --- |
| `%title%` `%artist%` `%album%` `%albumartist%` | `%albumartist%` falls back to the artist when there is none |
| `%year%` `%genre%` `%track%` `%tracktotal%` `%discnumber%` `%disctotal%` | the genre is the first one only |
| `%releasetype%` `%label%` `%publisher%` `%media%` `%discsubtitle%` `%composer%` `%grouping%` `%mood%` `%bpm%` | |
| `%filename%` `%extension%` `%codec%` | the current file |
| `%artist_romanized%` `%album_translated%` `%title_romanized%`… | any field in another form (see [Romanization and translation](#romanization-and-translation)); the original when there is no other form, so it is always a usable name |
| `%romanized%` `%translated%` | the title's romanization or translation (the file's `ROMANIZED` / `TRANSLATED` tags first). These are empty when they would only repeat the title, so `%title%[ (%romanized%)]` gives `Wolves` or `花束 (Hanataba)` |
| `$num(%track%,2)` | a number with zeros in front: `03` |
| `$if2(%albumartist%,%artist%)` | the first one that is not empty (`$if3` takes any number) |
| `$upper(x)` `$lower(x)` `$caps(x)` `$left(x,n)` `$right(x,n)` `$trim(x)` | |
| `$replace(x,a,b)` `$regexp(x,expr,with)` | |
| `[ ... ]` | an optional part, left out when a field in it is empty: `[%year% - ]%album%` |
| `\` | a new folder |
| `'text'` | text as it is (for `[`, `%`, `,` and `$`) |

Each folder and file name is made safe for Windows:

- `:` becomes ` -`;
- `"` becomes `'`;
- `? *` go;
- `< > |` become `_`;
- a `/` or `\` inside a field becomes `_` (so AC/DC is one folder);
- no dots or spaces are left at the end.

When two songs would get the same name, the second gets `(2)`. A file that is already there is never overwritten.

The lyrics next to a song (`.lrc`, `.txt` of the same name) move with it. The album's pictures (`cover.jpg`, `folder.jpg`, `front.png`…) are copied to its new folder. The library, its playlists, the queue and the history follow the files: plays, ratings and dates are kept. The song that is playing is left where it is and moved the next time.

Patterns of a library like `D:\Music\Moderna\Kanye West\Studio Albums\The Life of Pablo\13. Wolves.m4a`, from your root `D:\Music\Moderna` (with the release type extras below):

```text
%albumartist%\%releasetype%\%album%\$num(%track%,2). %title%
```

### Field rules

*Settings › Tags and files › File organizing › Field rules*

An extra changes what a field turns into in file names, so the pattern can stay simple. By default the release type gets these extras:

| `%releasetype%` | becomes |
| --- | --- |
| Album | Studio Albums |
| Live | Live Albums |
| anything else | its plural: EPs, Singles, Compilations, Soundtracks, Mixtapes, Remixes |

Each extra has three parts:

- **the field**, as in the pattern;
- **only when it is…**: one value, or empty for any value;
- **what it becomes**, where these are filled in:
  - `{value}`: the value;
  - `{plural}`: its English plural (Album → Albums, EP → EPs, Remix → Remixes, Story → Stories; Live stays Live);
  - `{upper}`, `{lower}`, `{caps}`.

The first extra that fits wins. A new extra for one value goes before that field's "any value" extra.

- **Add an extra…**: pick the field (or type another), the value, then what it becomes. As you type, an example shows at the bottom of the screen.
- Open an extra to change it, move it up or remove it.
- **Release types as folders** brings back the defaults above. **Remove all extras** clears them.

Extras only change file and folder names, never the tags.

## Romanization and translation

*Settings › Tags and files › Romanization and translation*

Names can be written into the tags in another form. This happens with **Clean the tags** (and with the automatic cleaning), and again after a MusicBrainz lookup, since MusicBrainz writes names as they are credited, often in their own script.

- **Artist name**:
  - **As it is** (the default);
  - **Romanized**: 宇多田ヒカル → Utada Hikaru;
  - **Translated (or romanized)**: the translation, or the romanization when there is none.
- **Keep original album artist** (on): when the artist changes form, the album artist keeps the original name. If the album artist is empty, it gets the original (main) artist, so the album still files under 宇多田ヒカル.
- **Match sort tags** (off): the artist sort and album artist sort tags get the Latin forms of the artist and album artist (translated ones when the artist is translated). Albums by 宇多田ヒカル then sort under U next to her romanized songs.
- **Title**, **Album name**: as it is, romanized, or translated.
- **Save title romanization/translation tags** (off): saved in the `ROMANIZED` and `TRANSLATED` tags, like an Mp3tag "Title → ROMANIZED" action. The patterns' `%romanized%` and `%translated%` read them.
- **Translation language**: English (the default), the app's language, or another language.
- **Translate Latin-script names** (off): normally only names in other scripts are translated, so `Os Mutantes` stays `Os Mutantes`.

Romanizations come from the same place as the romanized names shown in the library: kana, Hangul, Cyrillic and Greek are converted in the app, and kanji and hanzi are looked up online once. Your own romanizations (**Edit the romanization**) always win. Translations are looked up online once per name and language and kept in `%AppData%\HtpcPlayer\translations.json`. **Edit the translation** (in the library's *Tags* menu) sets your own; leave it empty to go back to the automatic one. Without internet, a name keeps the form it has.

The tag editor now shows the sort fields (artist, album artist, title, album) and the romanized and translated titles when a file has them.

## MusicBrainz

*Settings › Tags and files › MusicBrainz*

- **MusicBrainz matching**:
  - **Show me first** (the default): for each album it shows what MusicBrainz found. Each release shows its year, type, format (CD, Digital Media, 2×CD), country, number of tracks and label. Pick one and the changes come up song by song; open a song to see each field, old → new. Then choose:
    - **Apply**;
    - **Pick another release…**;
    - **Skip this album**;
    - **Stop**.

    **Search with other words…** searches again with another artist or album name.
  - **Apply when sure**: the best release is applied by itself when every song fits it well, by number and title, or by length. When it isn't sure, it asks as above. From the new music folder it never asks: those albums are left as they were and counted in the message at the end.
- **Fields to update**: title, artist, album, album artist, year, track and disc numbers, genre, label, release type, media and disc name. Untick what MusicBrainz should leave alone.
- **Full artist credits** (on): `Kanye West feat. Rihanna`. Off: only the main artist.
- **Use original release year** (on): the album's original year, not this edition's (a 2011 remaster of a 1973 album says 1973).
- **Full release date** (off): `2016-02-14` instead of `2016`.
- **Fill missing genres** (on): MusicBrainz's genres for the album, up to three, but only for songs that have no genre.
- **Download covers** (on): about 1200 pixels, for songs without a cover. **Replace existing covers** (off).
- **MusicBrainz: composer, work and movement** (on, in Categories): from MusicBrainz's recording and work links, the composer, the work (a movement's parent work), the movement's name and number, and the conductor. Only what MusicBrainz knows is filled in; nothing the song has is emptied.
- **Write MusicBrainz IDs** (off): the release, recording, artist and release group IDs (as Picard writes them), for other tools.

The release type follows MusicBrainz's: a secondary type comes first (`Compilation`, `Live`, `Soundtrack`, `Remix`, `Mixtape`, `DJ-mix`), otherwise the primary one (`Album`, `EP`, `Single`). With the release type extras (see [Field rules](#field-rules)), `%releasetype%` turns these into folder names like `Studio Albums`, `EPs`, `Live Albums`.

Albums are looked up one after another, and songs are grouped by album artist and album. Songs without an album use their folder's name. MusicBrainz asks apps to make at most one request a second, so a big batch takes a while.

## Lyrics download

*Settings › Tags and files › Lyrics download*

Lyra looks for lyrics in these sources, in the order you set:

- **LRCLIB**: an open lyrics database, mostly synced. It matches by title, artist, album and length.
- **NetEase Cloud Music** and **QQ Music**: synced, very good for Chinese, Japanese and Korean music.
- **Musixmatch**: the largest synced catalogue.
- **Kugou**: synced.
- **Megalobiz**: user-made `.lrc` files.
- **Genius** and **lyrics.ovh**: plain text only.

Only LRCLIB is an open API. The others are the services' own web endpoints, used the way their apps use them. Any of them can stop working without warning; when one fails, the next one is tried.

A found song must have a similar title and artist, and when both lengths are known, they must be within 12 seconds of each other. A title in another script (romanized here, the original there) still matches when the artist and the length agree. The first source with **synced** lyrics wins. Plain text is used only when no source has synced lyrics, unless **Prefer synced lyrics** is off.

- **Automatic lyrics download** (on): a song that starts without lyrics (no `.lrc`, `.elrc`, `.srt`, `.vtt` or `.txt` next to it, nothing in its tags) gets them in the background. They show up as soon as they're found.
- **Save lyrics as**: how lyrics found in the background or for many songs are saved:
  - **.lrc file next to the song** (the default): `.txt` for plain text;
  - **In the song file**: its lyrics tag (`USLT`, `LYRICS`, `©lyr`…). The song that is playing gets it once it stops, like a tag edit;
  - **Both**.
- **Lyrics sources**: A turns a source on or off, and ← → moves it.
- **Prefer synced lyrics** (on).
- **Notify on automatic downloads** (off): a message for lyrics fetched by themselves: which source they came from and whether they're synced, or that nothing was found, or that the song is instrumental. Searching by hand always says how many versions were found.
- **Genres to skip**: `Classical; Instrumental` by default. They can still be looked up by hand.
- **Retry missing lyrics after**: 7, 30 (the default), 90 or 365 days, or never. Songs a source says are instrumental aren't looked up again by themselves. Remembered in `lyrics-misses.json`.
- **Download lyrics for new music** (on): the new music folder looks them up after MusicBrainz and before putting the songs in place, so the `.lrc` files move with them.

By hand, in the library's *Tags and files* menu (and for the playing song, in the lyrics options on Now Playing: hold the lyrics button):

- **Find lyrics…** (one song): every source is asked at once. Each version shows its source, whether it's synced and its first line. Pick one, then choose how to save it: `.lrc` file, in the song file, or both (your default is marked). It replaces the lyrics the song had.
- **Share its lyrics on LRCLIB…** (one song): sends the song's own lyrics to LRCLIB for everyone, after asking. It sends the synced version when the song has one (its `.lrc`, the synced tag, or a tag holding LRC), with the words without timestamps beside it; otherwise the plain text. LRCLIB needs the title, artist, album and length. Before it accepts lyrics, LRCLIB asks for a small proof of work against spam; the app solves it in the background, which takes a few seconds.
- **Find lyrics for these songs…** (an album, artist or disc): starts with your default way of saving (← → changes it for this time). You choose whether songs that already have lyrics get replaced; off by default.

## New music

*Settings › Tags and files › New music*

- **New music folder**: the folder where downloads arrive, like `D:\Music\Soulseek\complete`. It can't be one of your music folders.
- **New music**:
  - **Review first** (the default): new releases wait in the review until you add them (below).
  - **Add automatically**: new songs go through every step by themselves, as in 2.0.0.
- **Review new music…**: opens the review. It shows how many releases are waiting.
- **Refused releases**: what happens to the files of a release you refuse:
  - **Move to "_Refused"** (the default): a `_Refused` folder inside the new music folder, which is never scanned;
  - **Leave them**: they stay, and aren't offered again;
  - **Recycle Bin**.
- **Watch for new files** (on): new files are noticed at once. Otherwise the folder is checked when the app opens and with **Scan now**.
- **Match on MusicBrainz** (on): for **Add automatically** only; automatic, and only when sure.
- **Organize into library** (on): renamed and moved into the root with your pattern. Off: the songs stay in the folder and only join the library.
- **Automatic tag cleanup**: the same setting as above.
- **Scan now**.

New music waits until its files have been quiet for 15 seconds and no other program has them open, so half-downloaded songs aren't taken.

### The review

The review is a full screen: the releases waiting on the left, the chosen one on the right (the cover now and the new one side by side, its MusicBrainz match, the actions as buttons) and its songs below. Each song shows the fields that change, **now → new**; Search shows every field. LB / RB go through the releases, selecting a song edits it, and X adds all the ready releases.

New songs are grouped into releases (one album in one folder). A message says how many are waiting. Open the review from the library's options (*Review new music*, with the count) or from the settings. In the background, the app looks each new release up on MusicBrainz and marks a match as **suggested** when it's sure; nothing is written until you add the release.

The list shows each release with its number of songs, its MusicBrainz state (suggested, chosen, no match) and its own state (new, ready, later). **Add the N ready releases** adds all the ones marked ready at once.

A release opens on:

- **Add to the library**: adds it now. It shows how many songs will change.
- **MusicBrainz release**: the suggested or chosen release. Opening it lists MusicBrainz's choices: year, type, format, country, tracks and label for each. **Search with other words…** tries another artist or album name. **Remove the MusicBrainz match** goes back to the file's own tags.
- **Cover**:
  - **Keep the current cover** (or **No cover**);
  - **Cover from MusicBrainz** (the Cover Art Archive), when the release has one. This is chosen by itself with a match when the songs have no cover, or always with **Replace existing covers**;
  - **Search other sources…**: the same sources as the tag editor's (iTunes, Deezer, TheAudioDB, Wikipedia, MusicBrainz), shown as pictures to pick from. The cover now (with its size) and MusicBrainz's come first, to compare; picking the cover now keeps it;
  - **Choose a picture file…**.
- **Category**: from its new music folder; change it here (it's written in the `CATEGORY` tag when it differs from where the songs end up).
- **Album details**: album, album artist, year, genre, release type and label, for all its songs (plus composer, work and conductor for classical; franchise, soundtrack type and title for soundtracks).
- **Songs**: every song, with `•` on the ones that change. Open one to edit its title, artist, track number and disc number.
- **Mark as ready** (add it with the others), **Later** (it stays in the list, but isn't added with the ready ones), **Refuse…** (asks first, Cancel first).

Adding a release writes the chosen tags and cover. This is a tag job with a backup, so the tag editor's *Undo the last edit* brings the old tags back. Then the songs join the library and go through the usual steps:

1. automatic tag cleanup (unwanted tags, tag fixes, romanization and translation);
2. lyrics;
3. organizing into the library.

The review is kept in `%AppData%\HtpcPlayer\library\new-music-review.json`, so it survives restarts.

### Adding automatically

With **Add automatically**, each batch:

1. joins the library;
2. is cleaned;
3. is looked up on MusicBrainz;
4. gets its lyrics;
5. is put in place.

A message says how many songs came in.

With **Copy (keep originals)**, the originals are left untouched (your download app can keep sharing them). The copies are cleaned, looked up and renamed in the library's folder. Files already taken in are remembered (`%AppData%\HtpcPlayer\library\new-music-done.txt`) and aren't taken twice.

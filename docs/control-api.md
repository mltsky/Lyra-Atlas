# Control API (for Game Bar widgets, Stream Deck, scripts)

*This guide is also in the apps' folder, as `Docs\Control API.md`.*

| App | Address |
|---|---|
| Lyra | `http://127.0.0.1:8975/api` |
| Atlas | `http://127.0.0.1:8976/api` |

The two apps use different ports, so both can run at the same time.

Lyra has a small HTTP API that other apps on the same computer can use. A Game Bar widget, a Stream Deck button, an AutoHotkey or PowerShell script, or a web page can use it to:

- read what's playing, including the volume, favorite and rating;
- control the player.

It only listens on `127.0.0.1`, so other computers can't reach it.

- On by default, at the addresses above.
- To turn it on or off, see its address, or change its port:
  - Lyra: Settings › Player and library › *Control API for other apps* and *Control API port*.
  - Atlas: Settings › Sharing and control.
- `remoteApiToken` in `config.json` sets a token. With a token, every call must send it, either in an `X-Api-Token` header or as a `token=` parameter.

Calls can be GET or POST. Parameters go in the query string, a form, or a JSON body. CORS is open, so a web page or a WebView can call it directly. Every command answers with the new state.

Windows' own media controls (the volume overlay, media keys, apps that read "now playing") don't carry favorite, rating or volume. This API does.

## Reading

| Call | Answer |
|---|---|
| `GET /api/state` | The state (see below). |
| `GET /api/events` | A [Server-Sent Events](https://developer.mozilla.org/docs/Web/API/Server-sent_events) stream. A `state` event comes right away, then on every change and once a second while connected. |
| `GET /api/cover` | The cover of the song (or the poster of the video) that's playing, as JPEG or PNG. Answers 404 when there's none. |

```json
{
  "app": "Lyra", "version": "2.0.0", "engine": "standalone", "connected": true,   // engine: standalone | musicbee | none (Atlas)
  "source": "music",                 // music | video | none
  "state": "playing",                // playing | paused | stopped
  "position": 61234, "duration": 245000,   // milliseconds
  "volume": 70, "muted": false,      // 0-100 (videos: 0-150)
  "shuffle": false, "repeat": "all", // none | all | one
  "track": {
    "title": "…", "artist": "…", "album": "…", "albumArtist": "…", "year": "2008", "genre": "…",
    "trackNo": "3", "rating": 4.5, "favorite": true, "banned": false, "url": "D:\\Music\\…",
    // classical songs only: the work, its part or act, the movement (number), and the kind of work with what its levels
    // are called (form: symphony, concerto, sonata, quartet, piano, suite, song, opera, ballet, passion, oratorio,
    // cantata, mass, other · sectionNoun: part | act · itemNoun: movement | number | song)
    "composer": "…", "work": "St Matthew Passion, BWV 244", "section": "Part One", "movement": 1,
    "movementName": "Chorus: Kommt, ihr Töchter, helft mir klagen", "form": "passion", "sectionNoun": "part", "itemNoun": "number"
  },
  "video": null,                     // while a video plays: {title, artist, show, season, episode, year, kind, favorite, watched, rating, plot}
  "cover": "/api/cover?v=12"          // changes when the cover changes; null when there's none
}
```

## Controls

| Call | What it does |
|---|---|
| `/api/play`, `/api/pause`, `/api/playpause` | Plays, pauses, or toggles. |
| `/api/next`, `/api/prev`, `/api/stop` | Next, previous, stop. A video's next and previous move between its chapters; stop closes the video. Previous restarts the song when it is past its first 3 seconds; `/api/prev?direct=true` always goes to the previous song. |
| `/api/seek?position=61000` or `?seconds=61` | Jumps to that point. |
| `/api/volume?value=70` | Sets the volume (0–100). `?delta=-10` changes it relative to the current volume. With no value it just returns the state. |
| `/api/volume/up?step=5`, `/api/volume/down?step=5` | Turns the volume up or down by the step. |
| `/api/mute?value=true\|false\|toggle` | Mutes or unmutes (toggle when no value is given). |
| `/api/favorite?value=true\|false\|toggle` | Loves or un-loves the playing song (`/api/love` is the same). While a video plays, it's the video's favorite (♥) in the video library. |
| `/api/watched?value=true\|false\|toggle` | Marks the playing video as watched or not (videos only). |
| `/api/ban?value=true\|false\|toggle` | Bans or un-bans the playing song. |
| `/api/rating?value=4.5` | Sets the rating, 0 to 5 in half stars (0 clears it). |
| `/api/shuffle?value=true\|false\|toggle` | Shuffle. |
| `/api/repeat?value=none\|all\|one\|cycle` | Repeat. |

Errors answer `{ "ok": false, "error": "…" }`:

- 400 for a bad value;
- 404 for an unknown call or no cover;
- 409 when nothing is playing or the player isn't connected.

Examples:

```powershell
Invoke-RestMethod http://127.0.0.1:8975/api/state
Invoke-RestMethod http://127.0.0.1:8975/api/favorite -Method Post
Invoke-RestMethod "http://127.0.0.1:8975/api/volume?value=40"
```

```js
const api = "http://127.0.0.1:8975/api";
new EventSource(api + "/events").addEventListener("state", e => render(JSON.parse(e.data)));
fetch(api + "/favorite", { method: "POST" });
```

## The app, its window and the video library

*Also in [integration.md](integration.md), with the process names and the command line.*

| Call | What it does |
|---|---|
| `GET /api/app` | The app: `app` (name), `id` (`music-player` / `media-center`), `version`, `process` (`Lyra` / `Atlas`), `pid`, `exe`, `port`, `dataFolder`, `window` (`normal` / `fullscreen` / `minimized` / `hidden`), `mini`, `tray`. |
| `/api/window?action=show\|hide\|tray\|toggle\|minimize\|fullscreen\|windowed\|mini\|mini-toggle\|mini-hide\|main-here\|mini-here\|mini-nofocus\|exit` (`&focus=false`: the mini player without taking the keyboard) | Shows the window, hides it to the tray, switches it, the mini player, or closes the app. |
| `GET /api/library?list=continue\|recent\|unwatched\|favorites\|movies\|shows\|anime\|other\|all&limit=20&q=text` | Videos from the library: id, titles, year, show/season/episode, progress, watched, favorite, rating, genres, plot, and the addresses of their pictures. |
| `GET /api/poster?id=…`, `GET /api/backdrop?id=…` | A video's poster or backdrop (an episode's show's when it has none). |
| `/api/play-item?id=…&where=full\|mini` | Plays that video in the main window, or (Atlas) in the mini player. |

## Atlas

Atlas has the same API on its own port (8976). There's no music in it, so:

- `track` is always `null`;
- the state is the video's while one plays;
- `/api/favorite` and `/api/watched` apply to the video;
- the music-only commands answer 409. Those are ban, rating, shuffle and repeat, and the playback commands when no video plays.

## Game Bar widgets (UWP)

Game Bar widgets are UWP apps. By default Windows doesn't let a UWP app connect to `127.0.0.1` on another app. To allow it:

1. In the widget's `Package.appxmanifest`, add the *Private Networks (Client & Server)* capability (`privateNetworkClientServer`).
2. Exempt the widget from the loopback block once, from a command prompt opened as administrator:
   ```
   CheckNetIsolation LoopbackExempt -a -n=<the widget's Package Family Name>
   ```
   Visual Studio does this by itself while you debug the widget (*Allow local network loopback*, on by default). An installed build needs the command.

Then the widget can call the API with `HttpClient` or `Windows.Web.Http.HttpClient`. For live updates, either:

- poll `/api/state` about once a second; or
- read `/api/events` as a stream.

## Phone remote

Lyra has a second server for the Android remote app, on the home network. It is **off by default**. Turn it on in Settings › Player and library › Sharing and control › *Phone remote*.

| | |
|---|---|
| Address | `http://<this computer's address>:8977/api` (the port can be changed) |
| Finding the computer | UDP broadcast of `HTPC-PLAYER-DISCOVER` to port 8978. The computer answers with the same JSON as `/api/hello` |
| Who may use it | Only paired phones, each with its own key in the `X-Api-Token` header (or `token=`) |

Answers bigger than 4 KB in JSON or text are compressed with gzip when the request says `Accept-Encoding: gzip`.

Windows may ask once to allow the app on private networks. Answer *Allow*, or the phone can't reach it.

### Pairing

1. On the computer: *Pair a phone…* shows a 6-digit code for 5 minutes, and this computer's address.
2. The phone sends `POST /api/pair` with `code=123456&name=Pixel 8`. The answer is `{ "ok": true, "token": "…", "name": "<computer>", "version": "…" }`.
3. The phone keeps the token. The computer keeps only its SHA-256 hash, in `pairedPhones` in `config.json`.

After 5 wrong codes, pairing is cancelled. *Paired phones* lists each phone with when it was last seen, and forgetting one stops its key at once.

`GET /api/hello` needs no key. It answers `app` (`htpc-player`), `api` (1), `name`, `version`, `port` and `pairing` (whether a code is shown now).

### Controls and state

These work as in the control API above: `/api/state`, `/api/events` (`state` events, plus `library` with `{ "rev": n }` when the library changes, and `lyrics` with `{ "url" }` when the song playing gets its lyrics), `/api/cover`, play, pause, playpause, next, prev, stop, seek, volume, mute, favorite, ban, rating, shuffle and repeat. `/api/window` and the video library aren't available to the phone.

### The phone's endpoints

Songs are named by their `url` (the file's path on this computer).

| Call | What it does |
|---|---|
| `GET /api/phone/info` | `name`, `version`, `engine` (`standalone` / `musicbee`), `connected`, `rev` (the library's version), `loaded`, `categories`, `lyricSearch`, `lyricsEdit`, `folders` (the music folders' names), `theme` (`accent`, `text`, `secondary`, `dim`, `panel` as `#RRGGBB`, `accentFromAlbum`, `miniBackground`, `miniDim`), `session` (changes when the app starts again: with `rev`, the same library) |
| `GET /api/phone/tracks?category=&offset=0&limit=2000` | The library's songs, every category or one (`modern`, `classical`, `soundtracks`), in pages: `rev`, `total`, `offset`, `tracks`. Each song has only the fields it has: `url`, `title`, `artist`, `album`, `albumArtist`, `year`, `genre`, `track`, `disc`, `discs`, `discName`, `releaseType`, `rating` (0–5), `favorite`, `banned`, `category`, `composer`, `conductor`, `work`, `movement`, `movementName`, `opus`, `orchestra`, `soloists`, `franchise`, `soundtrackType`, `soundtrackFor`, `cover` (the song whose cover the album uses). While the library loads: `{ "loading": true, "loaded", "total" }` |
| `GET /api/phone/art?url=&size=300` | A song's cover as a JPEG, at most `size` px (64–1600), kept in `PhoneArt` |
| `GET /api/phone/backdrop?url=&size=600&i=0&icon=` | A soundtrack's picture kept beside its songs (`soundtrack-…`, `franchise-…`, the wide ones first; `i` picks one). `icon=1`: the one for a small square (a franchise's own `franchise-…` first, not a wide background) |
| `GET /api/phone/video-art?id=&kind=poster\|fanart&size=300` | A video's poster (or fanart); for the video playing with no picture, a still of it |
| `GET /api/phone/videos` | The video library (the phone's Videos page): `videos` (as in `/api/library`, plus `artist`, `set`, `collection`, `hasPoster`) and `playing` (the id of the video playing, or null) |
| `POST /api/phone/play-video?id=&resume=1` | Plays a video on the PC (`resume=0`: from the start). In the desktop mode it plays in the Videos tab |
| `GET /api/phone/artist-art?name=&size=300` | The artist's photo (the chosen one, else the downloaded one) |
| `GET /api/phone/lyrics?url=` | A song's lyrics (the playing song's without `url`): `found`, `synced`, `source`, `lines` with `t` (ms, −1 when not synced), `text` and `words` (word timings, when there are). For the playing song, lyrics downloaded but not saved are sent too |
| `POST /api/phone/lyrics-save` `{ "url", "text", "mode": "lrc\|embed\|both" }` | Saves lyrics edited on the phone (synced ones with their `[mm:ss.xx]` times), as the PC saves its own: `mode`, or *Settings › Lyrics › Save as* without it. The playing song's are shown again. `info` has `lyricsEdit: true` when the PC can do it (2.34 and newer) |
| `GET /api/phone/lyric-search?q=` | *Search lyrics* (standalone mode): `items` with `url` and `line` |
| `POST /api/phone/play` `{ "urls": [...], "start": 0 }` | Plays these songs, from the one at `start` |
| `POST /api/phone/queue-add` `{ "urls": [...], "mode": "now\|next\|last\|shuffle" }` | Adds them to the queue |
| `GET /api/phone/queue?offset=0&limit=200` | The queue: `offset`, `current`, `hasMore`, `tracks` |
| `POST /api/phone/queue-move?from=&to=` | Moves the queue's song at `from` to `to` (places from the queue's start) |
| `POST /api/phone/queue-remove?index=` | Takes that song out of the queue |
| `POST /api/phone/queue-clear?upcoming=` | `upcoming=true` clears the songs after the one playing; otherwise clears the whole queue |
| `POST /api/phone/queue-jump?index=` | Plays the queue's song at that place |
| `GET /api/phone/playlists`, `GET /api/phone/playlist?url=` | The playlists (`url`, `name`) and a playlist's songs |
| `POST /api/phone/favorite` `{ "url", "value": true }`, `POST /api/phone/rating` `{ "url", "value": 0-5 }` | Any song's favorite and rating |
| `POST /api/phone/manifest` `{ "urls": [...], "extras": true }` | The files to download for these songs: `count`, `totalBytes`, `files` with `path`, `rel`, `size`, `mtime` (ms), `kind` (`track`, `lyrics`, `picture`, `info`), `base` (the start of `rel` that is the category's folder, e.g. `Música/Clássica`) and `category` |
| `GET /api/phone/file?path=` | One file, as it is. `Range: bytes=…` gets a part (206), so a download that stopped can go on |

`rel` is where the file goes on the phone. It starts with the music folder's name, then the same folders as here: `D:\Music\Artist\Album\01.flac` becomes `Music/Artist/Album/01.flac`. A file outside the music folders (MusicBee's) keeps its folders from the drive, with the drive letter first: `E/Rips/Album/01.flac`. With `extras`, these come along:

- the song's own `.lrc` and `.txt`;
- the pictures, `.json`, `.nfo` and `.cue` in its folder;
- the pictures in the folder above it (the artist's), when that isn't a music folder itself.

Only library songs and those files can be read. Anything else answers 403.

### The Android app

The remote app for these endpoints comes in its own zip (`htpc-remote-android-<version>.zip`), as an Android Studio project. Its `README.md` says how to build it and how to pair.

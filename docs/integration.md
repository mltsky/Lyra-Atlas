# Integrating with Lyra and Atlas

This guide is for another app on the same PC: a Game Bar overlay, a launcher, a Stream Deck plugin, a script. It covers how to:

- find the two apps;
- start them, including hidden in the tray;
- read what they are playing and what is in their libraries;
- send them commands.

It also lists what changed when **HTPC Player** became **Lyra** and **HTPC Movies** became **Atlas** (version 2.0.0).

## 1. What was renamed (and what was not)

| | Before (1.0.x) | Now (2.0.0) |
|---|---|---|
| Music app's name | HTPC Player | **Lyra** |
| Video app's name | HTPC Movies | **Atlas** |
| Music app's program | `HtpcPlayer.exe` | **`Lyra.exe`** |
| Video app's program | `HtpcMovies.exe` | **`Atlas.exe`** |
| Process names (`Process.GetProcessesByName`) | `HtpcPlayer`, `HtpcMovies`, then `MusicPlayer`, `MediaCenter` (2.0–2.20) | **`Lyra`**, **`Atlas`** (2.21) |
| Window titles | "HTPC Player", "HTPC Movies" | **"Lyra"**, **"Atlas"** |
| Mini player window titles | "HTPC Player — mini", "HTPC Movies — mini" | **"Lyra — mini"**, **"Atlas — mini"** |
| `"app"` in the control API | "HTPC Player", "HTPC Movies" | **"Lyra"**, **"Atlas"** |
| Installer | `HtpcPlayer-Setup-<version>.exe` | `Lyra-Atlas-Setup-<version>.exe` |
| Start menu shortcuts | HTPC Player, HTPC Movies | Lyra, Atlas |
| "Start with Windows" (registry `HKCU\…\CurrentVersion\Run`) | value `HtpcPlayer`, then `MusicPlayer` / `MediaCenter` | values `Lyra` and `Atlas`, both with `--tray` |

**Unchanged.** These keep the old names on purpose, so settings, libraries and existing integrations keep working:

| What | Where / value |
|---|---|
| Install folder | `%LocalAppData%\Programs\HtpcPlayer\` (per-user install) or `C:\Program Files\HtpcPlayer\` (all users). Both programs are in this folder, side by side. |
| Lyra's data | `%AppData%\HtpcPlayer\` (`config.json`, `bridge.json`, `trace.log`, `crash.log`, libraries, covers) |
| Atlas's data | `%AppData%\HtpcMovies\` (the same files, its own) |
| Keys shared by both apps | `%AppData%\HtpcShared\keys.json` |
| MusicBee bridge file | `%AppData%\HtpcPlayer\bridge.json` (written by the MusicBee plugin) |
| MusicBee plugin | `mb_HtpcBridge.dll` ("HTPC Bridge") |
| Single-instance mutexes | `HtpcPlayer.SingleInstance`, `HtpcMovies.SingleInstance` |
| Command pipes | `\\.\pipe\HtpcPlayer.Commands`, `\\.\pipe\HtpcMovies.Commands` |
| Control API ports | Lyra **8975**, Atlas **8976** |

**What to change in an app that knew the old names**

- **Finding the process.** Look for `Lyra` and `Atlas`. Keep `MusicPlayer`, `MediaCenter`, `HtpcPlayer` and `HtpcMovies` as fallbacks if older installs should still be found.
- **Finding the program file.** Use `<install folder>\Lyra.exe` and `<install folder>\Atlas.exe`. The usual per-user path is `%LocalAppData%\Programs\HtpcPlayer\Lyra.exe`. The installer deletes the old `HtpcPlayer.exe` and `HtpcMovies.exe`.
- **Media apps lists**, such as the list of apps whose window is a "media player": add `Lyra` and `Atlas` (and the older `MusicPlayer` and `MediaCenter`).
- **DS4Windows auto-profile rules** keyed on `HtpcPlayer.exe`: point them to `Lyra.exe`. Add `Atlas.exe` if Atlas should use the same profile.
- **Anything showing the name**, such as "HTPC Player": change it to "Lyra" or "Atlas". Better, take the name from the API's `"app"` field.
- **Nothing to change** for the data folders, `bridge.json`, the pipes, the mutexes or the ports.

## 2. Finding them

- **Is it running?** Either:
  - `Process.GetProcessesByName("Lyra")` / `("Atlas")`;
  - the named mutex `HtpcPlayer.SingleInstance` / `HtpcMovies.SingleInstance` exists;
  - `GET http://127.0.0.1:8975/api/app` (or `:8976`) answers.
- **Where is it installed?** Try these in order:
  1. A running process's `MainModule.FileName`, or `exe` from `/api/app`.
  2. The `Lyra` / `Atlas` values under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. These exist only if "start with Windows" was chosen; strip the quotes and ` --tray`.
  3. The Start menu shortcuts *Lyra.lnk* and *Atlas.lnk*.
  4. `%LocalAppData%\Programs\HtpcPlayer\` and `%ProgramFiles%\HtpcPlayer\`.
- **Is it hidden in the tray?** `/api/app` → `"window": "hidden"` and `"tray": true`.

## 3. Starting them, and commands from the command line

*Every argument, with examples: [command-line.md](command-line.md).*

Each app runs only once. Starting the program again while it is open passes its arguments to the open copy through the named pipe, and the new process exits at once. So the same command line both starts the app and sends commands to it once it is running.

| Argument | What it does |
|---|---|
| `--tray` (also `--hidden`, `--minimized`, `--start-hidden`) | **First start:** opens hidden in the tray. There is no splash screen and no window; the tray icon brings it back. **Already running:** hides the main window to the tray. |
| `--hide`, `--hide-main` | Hides the main window to the tray (already running). |
| `--show`, `--show-main`, `--main` | Shows the main window (restores it from the tray or minimized). |
| `--toggle-main` | Hides or shows the main window. |
| `--main-here`, `--mini-here` | Brings the main window or the mini player to the virtual desktop being shown (Win+Tab) and shows it. |
| `--mini-size=N` | The mini player's size (`1` or `100%` normal). |
| `--mini-nofocus`, or `--no-focus` with a mini player argument | Opens the mini player without taking the keyboard. |
| `--exit` / `--quit` | Closes the app (already running). |
| `--mini`, `--show-mini` | Opens the mini player. |
| `--hide-mini` | Closes the mini player. |
| `--toggle-mini` | Opens or closes the mini player. |
| `--mini-only` | Opens the mini player; on the first start the main window starts minimized (or hidden, with *Hide the main player in mini mode*). |
| `--search="text"` | Lyra: opens the mini player's library with that search. |
| `--mini-pos=X,Y` | Moves the mini player's card to those screen coordinates. |
| `--topmost=on\|off\|toggle` | Keeps the mini player on top or not. |
| `--play-pause`, `--next`, `--previous` | Playback. |

Examples:

```powershell
# start hidden in the tray (at sign-in, from a launcher)
& "$env:LOCALAPPDATA\Programs\HtpcPlayer\Atlas.exe" --tray
# bring it up later (it is already running: the arguments go to it)
& "$env:LOCALAPPDATA\Programs\HtpcPlayer\Atlas.exe" --show
```

```csharp
Process.Start(new ProcessStartInfo(exePath, "--tray") { UseShellExecute = false });
```

**Hidden start without arguments.** Each app also has *Settings › General › Start hidden in the tray*. With it on, the app always opens that way, unless it was started with `--show` or a mini player argument.

**Talking to the pipe directly**, without starting a process:

- Connect a `NamedPipeClientStream(".", "HtpcMovies.Commands", PipeDirection.Out)` (or `HtpcPlayer.Commands`).
- Write one UTF-8 line. It holds the arguments, separated by the character U+001F. For example `--show` alone, or `--mini` U+001F `--topmost=on`.

## 4. The control API (HTTP, this PC only)

| App | Address |
|---|---|
| Lyra | `http://127.0.0.1:8975/api` |
| Atlas | `http://127.0.0.1:8976/api` |

**How calls work**

- It listens on `127.0.0.1` only, so other computers can't reach it.
- Calls can be GET or POST. Parameters go in the query string, a form, or a JSON body.
- CORS is open.
- Every command answers with the new state.
- **Turning it on or off:**
  - Lyra: *Settings › Player and library › Control API for other apps*, where the port can also be changed.
  - Atlas: *Settings › Sharing and control*.
- **Token:** if `remoteApiToken` is set in the app's `config.json`, send it in an `X-Api-Token` header or as a `token=` parameter.

**Errors** answer `{ "ok": false, "error": "<code>" }`:

| Status | When |
|---|---|
| 400 | A bad value. |
| 404 | An unknown call, or no picture or video with that id. |
| 409 | Nothing to act on. |

Error codes that changed: Atlas's music-only commands now answer `no_music_in_media_center` (it was `no_music_in_htpc_movies`).

### 4.1 The app and its window

`GET /api/app`:

```json
{
  "app": "Atlas", "id": "media-center", "version": "2.0.0",
  "process": "Atlas", "pid": 12345, "exe": "C:\\Users\\…\\Programs\\HtpcPlayer\\Atlas.exe",
  "port": 8976, "dataFolder": "C:\\Users\\…\\AppData\\Roaming\\HtpcMovies",
  "window": "normal",       // normal | fullscreen | minimized | hidden (in the tray)
  "mini": false,            // the mini player is open
  "tray": true              // the tray icon exists
}
```

`id` is `music-player` or `media-center`.

`/api/window?action=…` changes the window. It answers with `/api/app`'s information, except `exit`, which answers `{ok, exiting}` and then closes the app.

| action | What it does |
|---|---|
| `show` | Shows the main window (from the tray or minimized) and brings it to the front. |
| `hide`, `tray` | Hides the main window to the tray. |
| `toggle` | Hides it if it is shown, shows it otherwise. |
| `minimize` | Minimizes it to the taskbar. |
| `fullscreen`, `windowed` | Full screen or a normal window. `fullscreen` also shows it. |
| `mini`, `mini-toggle`, `mini-hide` | Opens, toggles or closes the mini player. With `&focus=false`, `mini` and `mini-toggle` open it without taking the keyboard. |
| `mini-nofocus` | Opens the mini player without taking the keyboard: it shows in front, and the game keeps the keyboard and controller. |
| `main-here`, `mini-here` | Brings the main window or the mini player to the virtual desktop being shown, and shows it. |
| `exit` | Closes the app (the same as its Exit button). |

### 4.2 What is playing

`GET /api/state` returns the state. `GET /api/events` is a Server-Sent Events stream: a `state` event comes right away, then on every change and once a second.

```json
{
  "app": "Atlas", "version": "2.0.0", "engine": "none", "connected": true,  // engine: standalone | musicbee (Lyra) | none (Atlas)
  "source": "video",                 // music | video | none
  "state": "playing",                // playing | paused | stopped
  "position": 61234, "duration": 6576000,   // milliseconds
  "volume": 70, "muted": false,      // music 0-100, videos 0-150
  "shuffle": false, "repeat": "none",
  "track": null,                     // Lyra: {title, artist, album, albumArtist, year, genre, trackNo, rating, favorite, banned, url}
  "video": {                         // while a video plays (in Atlas, or a music video / DVD in Lyra)
    "title": "Maborosi", "artist": null, "show": null, "season": null, "episode": null, "year": 1995,
    "kind": "Movie", "favorite": false, "watched": false, "rating": 7.3, "plot": "…"
  },
  "cover": "/api/cover?v=video-…"     // changes when the picture changes; null when there is none
}
```

`GET /api/cover` returns the playing song's cover, or the playing video's poster, as JPEG or PNG.

### 4.3 The video library (mostly Atlas)

`GET /api/library?list=<list>&limit=20&q=<text>`

| list | What it returns |
|---|---|
| `continue` | Videos started and not finished, the latest first. |
| `recent` | The newest in the library. |
| `unwatched` | Not watched and not started, the newest first. |
| `favorites` | Videos marked as favorites. |
| `movies` | All the films. |
| `shows` | All the episodes of TV shows. |
| `anime` | All the anime, episodes and films. |
| `other` | All the other videos. |
| `all` | Everything. |

`q` filters by title, original title, show, episode title or artist. `limit` is 1 to 500.

```json
{
  "list": "continue", "count": 1,
  "items": [{
    "id": "…", "title": "Maborosi", "originalTitle": "幻の光", "displayTitle": "幻の光 (Maborosi)",
    "kind": "Movie", "year": 1995, "show": null, "season": null, "episode": null, "episodeTitle": null,
    "runtimeMin": 110, "rating": 7.3, "genres": ["Drama"],
    "inProgress": true, "resumeMs": 1009000, "watched": false, "favorite": false,
    "added": "2026-11-01T…", "lastPlayed": "2026-11-20T…", "plot": "…",
    "poster": "/api/poster?id=…", "backdrop": "/api/backdrop?id=…"
  }]
}
```

`displayTitle` follows the app's titles setting. Each item's pictures can be fetched separately:

- `GET /api/poster?id=…` gives the poster (an episode falls back to its show's);
- `GET /api/backdrop?id=…` gives the backdrop.

Both return JPEG or PNG.

`/api/play-item?id=…&where=full|mini` plays that video:

- `full` (the default) plays it in the main window;
- `mini` plays it in Atlas's mini player, the floating video.

### 4.4 Controls

| Call | What it does |
|---|---|
| `/api/play`, `/api/pause`, `/api/playpause` | Plays, pauses, or toggles. |
| `/api/next`, `/api/prev`, `/api/stop` | Next, previous, stop. For a video, next and previous move between chapters, and stop closes it. |
| `/api/seek?position=ms` or `?seconds=s` | Jumps to that point. |
| `/api/volume?value=0-100` or `?delta=±n` | Sets the volume, or changes it relative to the current volume. |
| `/api/volume/up?step=5`, `/api/volume/down?step=5` | Turns the volume up or down by the step. |
| `/api/mute?value=true\|false\|toggle` | Mutes or unmutes. |
| `/api/favorite?value=…` (`/api/love`) | Loves the playing song, or marks the playing video as a favorite. |
| `/api/watched?value=…` | Marks the playing video as watched or not (videos only). |
| `/api/ban`, `/api/rating?value=0-5`, `/api/shuffle`, `/api/repeat?value=none\|all\|one\|cycle` | Lyra only. |

### 4.5 Game Bar widgets (UWP)

A UWP widget needs two things to reach `127.0.0.1`:

1. The `privateNetworkClientServer` capability in its manifest.
2. A loopback exemption, run once as administrator:
   ```
   CheckNetIsolation LoopbackExempt -a -n=<the widget's Package Family Name>
   ```

A desktop (Win32) overlay needs neither.

## 5. Windows' media controls

Both apps publish what is playing to Windows' System Media Transport Controls: the media overlay, the lock screen and the media keys. The session belongs to the process `Lyra.exe` or `Atlas.exe`. An app that reads `GlobalSystemMediaTransportControlsSessionManager` sees the source by that program name, so look for `Lyra` or `Atlas` (older versions: `MusicPlayer`, `MediaCenter`, `HtpcPlayer`, `HtpcMovies`). Volume, favorites and ratings are not in that session; they are only in the API.

## 6. A quick check list for a Game Bar app

1. **Detect.** Look for the processes `Lyra` and `Atlas`, with `MusicPlayer`, `MediaCenter`, `HtpcPlayer` and `HtpcMovies` as legacy fallbacks. Or call `GET /api/app` on 8975 and 8976.
2. **Launch hidden.** Run `"<install folder>\Atlas.exe" --tray`. To show it later, call `/api/window?action=show`, or run the program again with `--show`.
3. **Now playing card.** Use `GET /api/events` (or poll `/api/state` every second) and `GET /api/cover`. Use the `app` field as the card's title.
4. **Continue watching shelf.** Use `GET http://127.0.0.1:8976/api/library?list=continue&limit=10` and each item's `poster`. Play one with `/api/play-item?id=…`.
5. **Buttons.** Use `/api/playpause`, `/api/next`, `/api/prev`, `/api/volume/up`, `/api/volume/down`, `/api/favorite`, `/api/window?action=toggle`, `/api/window?action=mini-toggle`.
6. **Close.** Use `/api/window?action=exit`, or run the program with `--exit`.
7. **Data.** The MusicBee bridge is still `%AppData%\HtpcPlayer\bridge.json`. Logs are in each app's data folder (`trace.log`, `crash.log`).

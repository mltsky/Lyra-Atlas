---
title: Writing plugins
---
# Writing a plugin

A plugin is a folder with a **`plugin.json`**. It does not contain code: it declares **actions** that appear in the option menus, and each action does one simple thing — open a link, copy a text, show a message, or (with permission) run a program already on the computer.

```json
{
  "id": "genius-search",
  "name": "Genius search",
  "version": "1.0.0",
  "author": "You",
  "description": "Adds a menu item that opens the song on Genius.",
  "minAppVersion": "1.0.0",
  "actions": [
    {
      "id": "open",
      "title": { "en": "Open on Genius", "pt-BR": "Abrir no Genius" },
      "places": ["track", "nowplaying"],
      "type": "openUrl",
      "url": "https://genius.com/search?q={artist}+{title}",
      "requires": ["title"]
    }
  ]
}
```

Put the folder in `%AppData%\HtpcPlayer\Plugins\<id>`, or zip it and drag it onto the player.

## Manifest

| Field | Meaning |
|---|---|
| `id` | unique, letters / digits / `-` / `_` / `.` |
| `name`, `version`, `author`, `description`, `homepage` | shown in the plugin details |
| `minAppVersion` | the plugin is ignored by older players |
| `permissions` | `["run"]` if an action runs programs, or the plugin has a `service` (the user has to allow it) |
| `actions` | the list below |
| `service` | optional: a program of the plugin's own that the app runs while it's used (see *Service plugins* below) |
| `settings` | optional: the plugin's own settings, shown in its menu and its window (see below) |
| `stream` | optional: a streaming service's web player as a tab of the desktop mode (see *Streaming plugins* below) |

## Actions

| Field | Meaning |
|---|---|
| `id` | unique inside the plugin |
| `title` | a text, or an object per language (`en`, `pt-BR`, `es`); falls back to `en` |
| `shortTitle` | optional shorter title (same format as `title`), used when the user picks *Short* menu text |
| `places` | where it appears: `track` (track options, queue), `nowplaying` (options of the playing track), `album`, `artist`, `tools` (the desktop mode's Tools menu). `track` actions also appear on Now Playing |
| `type` | `openUrl`, `copy`, `toast`, `run`, `video`, `webview` or `source` |
| `requires` | fields that must not be empty for the action to show, e.g. `["artist","title"]` |

Types:

- **`openUrl`** — `url`: opened in the default browser. Only `http` and `https` are allowed. Field values are URL-encoded for you.
- **`copy`** — `text`: copied to the clipboard.
- **`toast`** — `text`: shown as a message.
- **`video`** — plays a video **inside the player**. `source` is `"youtube"` (the only one for now) and `query` is the search text (default `"{artist} {title} official music video"`). The player searches YouTube, plays the first result, and lets you jump to the other results. See *Video playback* below.
- **`webview`** — opens `url` in the player's built-in browser (same overlay as `video`).
- **`source`** — opens a music source plugin's **Find music** window (desktop mode) or menu (TV mode), searching for `query` (`""`: no search yet). Only for plugins with a `service` that can `search`.
- **`run`** — `command` (a file inside the plugin folder, or a program on the `PATH`) and `args` (a list, one argument per item, passed without a shell). Needs `"permissions": ["run"]` **and** the user allowing it.

## Fields

Use `{field}` in `url`, `text` and `args`:

`{title}` `{artist}` `{albumArtist}` `{album}` `{year}` `{genre}` `{path}` (full file path) `{file}` (file name) `{query}` (artist and title together), `{search}` (the video search text, including the user's custom one — see below).

In `openUrl` the value is URL-encoded; add `:raw` (`{title:raw}`) to avoid that. For an album the title/path are empty; for an artist only the artist fields are filled — use `requires` so an action shows only where it makes sense.

## Video playback

`video` and `webview` use the **Microsoft WebView2 runtime** (included in Windows 11 and in current Windows 10; otherwise install the "Evergreen" runtime from Microsoft). If it is missing, or the mini player is in use, the action quietly opens the same search in your **default browser** instead.

While a video is open: **A / Enter** play-pause, **← →** seek 10 s, **↑ ↓** volume of the video, **LB / RB** (Page Up / Down) other search result, **Options** switch between the embedded player and the full YouTube page (some label-owned videos refuse to be embedded), **B / Esc** close. With the mouse, use the buttons in the top bar. The video replaces the music as what is playing: the music stops when the video starts, and starting music closes the video.

## User settings that affect plugins

Settings → Add-ons → *Videos*: **Video button on Now Playing** (a button in the control row that plays the first video action), **Plugin menu text** (original / short), **Video search text** (default `{artist} {title} official music video`; fields `{artist} {title} {album} {year}`). Each action of a plugin can be switched off in Plugins → the plugin → *Menu items*.

## Service plugins

A plugin can bring a program of its own — the Soulseek plugin does. The app starts it the first time it's used (after the user allows it, once), and stops it 10 minutes after it was last used (never while it downloads or uploads), and always when the app closes: the program belongs to a Windows job that ends with the app, gets `--lyra <app's process id>` on its command line, and should end when its standard input closes.

```json
"permissions": ["run", "network"],
"service": { "command": "bin\\MySource.exe", "capabilities": ["search", "download", "share"], "protocol": 1 }
```

The program talks to the app in **lines of JSON** on its standard input and output (nothing else may be written to its output; its error output goes to the app's trace):

| The app sends | Meaning |
|---|---|
| `{"cmd":"start","settings":{...},"download_dir":"...","app":"Lyra 2.37.0"}` | sign in, with the plugin's settings |
| `{"cmd":"search","id":"s1","query":"..."}` / `{"cmd":"search_stop","id":"s1"}` | a search |
| `{"cmd":"download","id":"d1","user":"...","folder":"...","dest":"...","files":[{"name":"...","size":123}]}` | download an album into `dest` (always inside `download_dir`) |
| `{"cmd":"download_cancel","id":"d1"}` | |
| `{"cmd":"share","files":["D:\\Music\\..."]}` | the library's files to share (empty: share nothing) |
| `{"cmd":"quit"}` | |

| The program sends | Meaning |
|---|---|
| `{"type":"status","state":"connecting" / "online" / "failed","message":"...","user":"..."}` | how it is |
| `{"type":"result","id":"s1","user":"...","folder":"...","free":true,"speed":0,"queue":0,"files":[{"name","size","bitrate","bitdepth","samplerate","length"}]}` | one folder found |
| `{"type":"search_done","id":"s1"}` | |
| `{"type":"download","id":"d1","state":"queued" / "waiting" / "downloading" / "done" / "failed" / "cancelled","files_done":3,"files":12,"bytes":0,"total":0,"speed":0,"file":"...","message":"..."}` | a download's progress; at `done` the app moves the folder to the new-music folder |
| `{"type":"shared","files":0,"folders":0}`, `{"type":"uploads","active":0,"done":0}`, `{"type":"notice","message":"..."}` | |

### Server plugins

A service with the `server` capability (the media server) runs while Lyra is open, when its setting `enabled` is on.
Its `start` also has `data_dir` (its own folder), `vlc_dir` (Lyra's VLC), `music_video_library` and `atlas_library`
(the video libraries' files). Then `{"cmd":"library","file":"..."}` gives it the library (written again a little after
it changes). It can ask Lyra things — `{"type":"ask","id":"q1","what":"playlists"}` (also `set_favorite` with `url` and
`value`, `set_rating` with `url` and `rating` 0–5) — and Lyra answers `{"cmd":"answer","id":"q1","data":{...}}`. It
reports `{"type":"status","state":"online","port":4040,"addresses":[...]}` and `{"type":"activity","streams":1,"client":"..."}`.
Its action type is `server` (opens its window).

### Streaming plugins

A plugin with a `stream` section adds a button beside the desktop mode's settings; it opens the service's own web page as a tab (in the app's WebView2, signed in as the user). YouTube Music and Spotify are plugins like this, each a `.lyraplugin` of its own (`plugins/ytmusic`, `plugins/spotify`).

```json
"stream": { "home": "https://music.youtube.com/", "script": "bridge.js", "icon": "play" }
```

`home` (https only) is the page the tab opens; `script` is a file of the plugin (never outside its folder); `icon` a `.png` of the plugin (white on a transparent background) or a name of the app's icons. The script runs only on pages of `home`'s site (and its sub-domains), before the page's own scripts, and defines `window.__lyra`:

| | |
|---|---|
| `poll()` | called once a second: returns a JSON **text** `{"title","artist","album","cover","pos","dur","vol","muted","playing","href"}` — `pos` and `dur` in seconds, `vol` 0..1 (`-1` unknown), `cover` an image address. An empty title means nothing is loaded. |
| `cmd(name, value)` | the app's controls: `toggle`, `play`, `pause`, `next`, `prev`, `seek` (seconds), `volume` (0..1) |

What `poll()` says is turned into the app's own state: the bar, Now playing, the mini player, the Windows media controls, the control API, Discord and Last.fm follow it, and it is counted in the listening stats. A song of the library started meanwhile takes over and the page is paused.

### Settings

```json
"settings": [
  { "id": "username", "type": "text", "required": true, "title": { "en": "User name" }, "help": { "en": "..." } },
  { "id": "password", "type": "password", "required": true, "title": { "en": "Password" } },
  { "id": "share", "type": "toggle", "default": "true", "title": { "en": "Share my library" } },
  { "id": "listen_port", "type": "number", "default": "50300", "min": 1024, "max": 65535, "title": { "en": "Port" } }
]
```

Types: `text`, `password` (kept encrypted for the Windows user, with DPAPI), `toggle` (`"true"` / `"false"`), `number` (kept within `min` and `max`), `choice` (one of its `options`: `[{ "value": "home", "title": { "en": "Home" } }]`). `required` ones must be filled in before the program starts. Two ids mean something to the app: `share` (whether the library is sent to share) and `stay_online` (not stopped when unused). They're kept in `%AppData%\HtpcPlayer\plugin-settings\<id>.json`.

### Packages

Zip the plugin's folder and name it **`.lyraplugin`**: a double-click installs it (the installer registers the extension), and so does dragging it onto the app, or *Install from a file*.

## Tips

- Plugins reload by themselves when you install, delete or switch one off; a plugin that is edited by hand loads on the next start (or install it again).
- A broken `plugin.json` is skipped silently; check it with any JSON validator.
- Updating: install the new zip over the old one.
- Ideas: *search lyrics on a site*, *open the album on Discogs / Bandcamp*, *copy "Artist – Title"*, *send to an external tag editor* (`run`).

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

(The old built-in **YouTube music video** plugin, `youtube-mv`, is gone: music videos are built in since 2.17. Its folder is deleted when the app starts, and a plugin with that id is not loaded.)

## Manifest

| Field | Meaning |
|---|---|
| `id` | unique, letters / digits / `-` / `_` / `.` |
| `name`, `version`, `author`, `description`, `homepage` | shown in the plugin details |
| `minAppVersion` | the plugin is ignored by older players |
| `permissions` | `["run"]` if an action runs programs (the user has to allow it) |
| `actions` | the list below |

## Actions

| Field | Meaning |
|---|---|
| `id` | unique inside the plugin |
| `title` | a text, or an object per language (`en`, `pt-BR`, `es`); falls back to `en` |
| `shortTitle` | optional shorter title (same format as `title`), used when the user picks *Short* menu text |
| `places` | where it appears: `track` (track options, queue), `nowplaying` (options of the playing track), `album`, `artist`. `track` actions also appear on Now Playing |
| `type` | `openUrl`, `copy`, `toast`, `run`, `video` or `webview` |
| `requires` | fields that must not be empty for the action to show, e.g. `["artist","title"]` |

Types:

- **`openUrl`** — `url`: opened in the default browser. Only `http` and `https` are allowed. Field values are URL-encoded for you.
- **`copy`** — `text`: copied to the clipboard.
- **`toast`** — `text`: shown as a message.
- **`video`** — plays a video **inside the player**. `source` is `"youtube"` (the only one for now) and `query` is the search text (default `"{artist} {title} official music video"`). The player searches YouTube, plays the first result, and lets you jump to the other results. See *Video playback* below.
- **`webview`** — opens `url` in the player's built-in browser (same overlay as `video`).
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

## Tips

- Reload plugins without restarting: **Settings → Add-ons → Reload plugins**.
- A broken `plugin.json` is skipped silently; check it with any JSON validator.
- Updating: install the new zip over the old one.
- Ideas: *search lyrics on a site*, *open the album on Discogs / Bandcamp*, *copy "Artist – Title"*, *send to an external tag editor* (`run`).

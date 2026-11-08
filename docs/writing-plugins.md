---
title: Writing plugins
---
# Writing a plugin

A plugin is a folder with a **`plugin.json`**. It does not contain code: it declares **actions** that appear in the option menus, and each action does one simple thing — open a link, copy a text, show a message, or (with permission) run a program already on the computer.

```json
{
  "id": "youtube-mv",
  "name": "YouTube music video",
  "version": "1.0.0",
  "author": "You",
  "description": "Adds a menu item that opens a YouTube search.",
  "minAppVersion": "1.0.0",
  "actions": [
    {
      "id": "watch",
      "title": { "en": "Watch music video on YouTube", "pt-BR": "Assistir ao clipe no YouTube" },
      "places": ["track", "nowplaying"],
      "type": "openUrl",
      "url": "https://www.youtube.com/results?search_query={artist}+{title}+official+music+video",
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
| `permissions` | `["run"]` if an action runs programs (the user has to allow it) |
| `actions` | the list below |

## Actions

| Field | Meaning |
|---|---|
| `id` | unique inside the plugin |
| `title` | a text, or an object per language (`en`, `pt-BR`, `es`); falls back to `en` |
| `places` | where it appears: `track` (track options, queue), `nowplaying` (options of the playing track), `album`, `artist`. `track` actions also appear on Now Playing |
| `type` | `openUrl`, `copy`, `toast` or `run` |
| `requires` | fields that must not be empty for the action to show, e.g. `["artist","title"]` |

Types:

- **`openUrl`** — `url`: opened in the default browser. Only `http` and `https` are allowed. Field values are URL-encoded for you.
- **`copy`** — `text`: copied to the clipboard.
- **`toast`** — `text`: shown as a message.
- **`run`** — `command` (a file inside the plugin folder, or a program on the `PATH`) and `args` (a list, one argument per item, passed without a shell). Needs `"permissions": ["run"]` **and** the user allowing it.

## Fields

Use `{field}` in `url`, `text` and `args`:

`{title}` `{artist}` `{albumArtist}` `{album}` `{year}` `{genre}` `{path}` (full file path) `{file}` (file name) `{query}` (artist and title together).

In `openUrl` the value is URL-encoded; add `:raw` (`{title:raw}`) to avoid that. For an album the title/path are empty; for an artist only the artist fields are filled — use `requires` so an action shows only where it makes sense.

## Tips

- Reload plugins without restarting: **Settings → Add-ons → Reload plugins**.
- A broken `plugin.json` is skipped silently; check it with any JSON validator.
- Updating: install the new zip over the old one.
- Ideas: *search lyrics on a site*, *open the album on Discogs / Bandcamp*, *copy "Artist – Title"*, *send to an external tag editor* (`run`).

# The MusicBee plugin (HTPC Bridge)

`mb_HtpcBridge.dll` runs inside MusicBee. It opens a **WebSocket server on 127.0.0.1** (your own computer only) and exposes MusicBee state and commands to the app.

## Install / enable

The installer copies it to `<MusicBee>\Plugins`. Then in MusicBee: *Edit → Preferences → Plugins → HTPC Bridge* (tick it). **Configure** shows the port (default `8765`), the token and the server status.

On start the plugin writes `%AppData%\HtpcPlayer\bridge.json` (`host`, `port`, `token`). The app reads it on every connection attempt.

## Test page

The plugin has a menu item that opens a built-in test page (`test-client.html`): paste the token, **Connect**, and you can see the state and drive MusicBee from a browser. `http://127.0.0.1:8765/` in a browser shows a short text message if the server is up.

## Security model

- Listens on loopback only; connections need the token (`ws://127.0.0.1:PORT/?token=TOKEN`).
- The app never sends arbitrary URLs for the plugin to download; cover search results are referred to by ids the plugin issued.
- Tag and cover changes are backed up (the 50 most recent) and can be undone.

## Custom fields (Disc name, Release type, Label)

MusicBee's plugin API cannot write a tag by name; it only sees the fields MusicBee knows, including Custom1–Custom16. Configure three custom fields called **Disc**, **Release Type** and **Label** (tag names `DISCNAME`, `RELEASETYPE`, `LABEL`) in MusicBee's tag preferences; the plugin finds them by label. If you used other labels, map them manually (`{"cmd":"set_field_mapping","field":"label","slot":"Custom5"}` or `map.label=Custom5` in the plugin's `settings.txt`). Until a field is configured, editing it is refused with `field_not_configured:<field>`.

## Files the plugin writes

`%AppData%\MusicBee\HtpcBridge\` (or MusicBee's data folder): `log.txt`, `settings.txt`, `backups\`.

## Protocol (version 1)

JSON messages. Full list with examples is in the plugin history ([docs/legacy/plugin-history.pt-BR.md](legacy/plugin-history.pt-BR.md), Portuguese); the summary:

**Server → app:** `hello`, `state`, `position`, `artwork`, `event` (`tags_changed`, `queue_changed`, `library_changed`, `playlists_changed`, `lyrics_ready`), `output_devices`, `ack`, plus replies (`tracks`, `queue`, `playlists`, `cover`, `tags`, `lyrics`, `backups`, job messages…).

**App → server (examples):**

```
{"cmd":"get_state"}   {"cmd":"play_pause"}   {"cmd":"next"}   {"cmd":"prev"}
{"cmd":"seek","position":30000}   {"cmd":"set_volume","value":0.5}
{"cmd":"get_tracks","offset":0,"limit":500}   {"cmd":"get_queue"}   {"cmd":"get_playlists"}
{"cmd":"play_tracks","urls":["…"],"start_index":0}
{"cmd":"queue_next","urls":["…"]}   {"cmd":"queue_last","urls":["…"]}
{"cmd":"set_favorite","urls":["…"],"value":true}   {"cmd":"set_rating","urls":["…"],"value":"3.5"}
{"cmd":"get_tags","url":"…"}   {"cmd":"set_tags","urls":["…"],"tags":{"genre":"Rock"}}
{"cmd":"search_covers","artist":"…","album":"…"}   {"cmd":"apply_cover","candidate_id":"…","urls":["…"]}
{"cmd":"get_lyrics"}
```

`get_tags` returns the editable tags plus read-only `properties` (kind, format, size, channels, sample rate, bitrate, duration, play/skip counts, last played, date added/modified), which the app's file-info panel shows.

`export_library` (plugin 2.0.0) pages through everything MusicBee knows about each song, for the [standalone player's import](standalone.md): `{"cmd":"export_library","offset":0,"limit":500}` → `library_export {offset, total, tracks:[{url, tags:{every editable field, custom fields included}, play_count, skip_count, last_played, date_added}]}` (dates in ISO 8601, UTC).

The app's own engine (the standalone mode) answers the same commands with the same messages, so the screens work the same with either. It adds `scan_library`, `sync_musicbee {method}` and the `local_notice` / `sync_done` messages.

The plugin reports its version in `hello` and `state`; the app warns when it is older than 1.0.0 (MusicBee mode only).

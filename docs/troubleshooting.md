# Troubleshooting

## The app cannot connect to MusicBee
1. MusicBee must be running with the plugin enabled (*Edit → Preferences → Plugins → HTPC Bridge*). In the plugin's **Configure** panel the server should say it is running.
2. Check that `%AppData%\HtpcPlayer\bridge.json` exists and is recent. If not, the plugin did not start — restart MusicBee.
3. Port busy? Change the port in the plugin's Configure panel (the app follows `bridge.json`).
4. Security software or a firewall blocking local connections: allow `127.0.0.1` / MusicBee.
5. Open `http://127.0.0.1:8765/` in a browser (use your port). A text message means the server is up.

## "The plugin is outdated"
The app needs plugin 1.0.0 or newer. Run the installer again (close MusicBee first) or copy the new `mb_HtpcBridge.dll` into `<MusicBee>\Plugins`.

## The installer cannot write to the Plugins folder
MusicBee is under `Program Files` and you installed for the current user only. Run the installer again and pick **Install for all users** (administrator), or use a portable MusicBee in a folder you own.

## Favorite heart does not light up in MusicBee
The plugin writes MusicBee's *Love* flag. If it does not change, send `%AppData%\MusicBee\HtpcBridge\log.txt` (it logs each attempt).

## Half-star album ratings
MusicBee's own "Album Rating" tag is not read. The album rating shown is the one you set in Lyra, or the average of the track ratings.

## Artist photo or biography missing
They come from TheAudioDB (with Deezer and Wikipedia as backups) and need internet the first time for each artist; lesser-known artists may have none. *Settings → Advanced → Clear cover and artist cache* forces a new lookup. The image **gallery** is saved after its first download; delete `%AppData%\HtpcPlayer\Gallery\<artist folder>` to fetch it again.

## The window does not come to the front
The app asks Windows to bring itself to the front on start and when returning from the mini player. If another app is stealing focus, click the taskbar entry once; please report it.

## Crashes and diagnostics
Unexpected errors are written to `%AppData%\HtpcPlayer\crash.log` and the app tries to keep running. If the app freezes, `crash.log` gets a *hang watch* note with its last steps and its memory and handles. `trace.log` in the same folder logs those numbers every 30 minutes. Send both files with a freeze report. *Settings → Advanced → Show developer options* reveals the data-folder button. `F9` shows a diagnostics overlay (layout and lyrics state) that is useful in bug reports together with a screenshot.

## Controller not detected
Settings → Controls and Guides → *Controller type*: try *XInput*. PlayStation controllers need Steam Input or DS4Windows (they present as an Xbox controller). The button guide style can be forced to PlayStation.

## Known limitations
- Library tracks are read in chunks of 500 on first open; very large libraries take a few seconds.
- Skipping to a track in the queue rebuilds the queue from that track.
- Undoing a cover change cannot remove a cover from a file that had none.
- The app plays nothing by itself: MusicBee must be running.

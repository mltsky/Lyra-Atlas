# Getting started

## Requirements

- Windows 10 or 11, 64-bit.
- **MusicBee** 3.x is optional: the player plays music by itself (the standalone mode). MusicBee is needed only for the MusicBee mode, or to import its library with the plugin (the XML export works without the plugin). See [The standalone player](standalone.md).
- A gamepad is optional (Xbox and compatible controllers work directly; PlayStation controllers work through Steam Input or DS4Windows). Keyboard and mouse always work.
- Internet is only needed for artist photos/biographies and a few optional features, see [Privacy](privacy.md).

You do **not** need to install .NET: the installer includes everything the app needs.

## Install

1. Run `Lyra-Atlas-Setup-<version>.exe` (from the repository's **Releases** page, or [build it](building.md)).
2. First dialog: install for *me only* (no administrator needed) or *all users*.
3. Components:
   - **Lyra** — the music player (always installed).
   - **Atlas** — the same app for movies, TV shows and anime (optional).
   - **HTPC Bridge (MusicBee plugin)** — only for the MusicBee mode or to import MusicBee's library through MusicBee. Untick it if you don't use MusicBee.
4. If you kept the plugin ticked, the next page asks for your **MusicBee folder** (the one with `MusicBee.exe`). It is detected automatically in the usual places. The plugin is copied to `<MusicBee folder>\Plugins`.
   - If that folder is under `Program Files` and you chose *me only*, the installer tells you it cannot write there: run the installer again and choose *all users* (it then asks for administrator rights).
5. Optional: desktop shortcut, start with Windows.

The installer also adds **Open with › Lyra**, **Play with Lyra** and **Add to Lyra's queue** to Explorer (see [Open with Lyra](open-with.md)).

**Close MusicBee before installing** (when you install the plugin), otherwise the plugin file may be in use.

## First run (the player's own library)

1. Start **Lyra**. A splash screen appears (any key skips it).
2. Settings → *Player and library* → **Your music** → add your music folders. The library fills in the background.
3. Pick the way you like to use it: the **TV mode** (full screen, controller), the **desktop mode** (`F12`, mouse), or the **mini player** (`F10`). Each opens the others.
4. Optional: *Ctrl+Alt+Space* anywhere opens the [quick search](quick-search.md).

## Enable the plugin in MusicBee

1. Start MusicBee.
2. *Edit → Preferences → Plugins* → find **HTPC Bridge** and tick it. Restart MusicBee if it asks.
3. (Optional) Click **Configure** on the plugin to see the port (default `8765`), the token and the server status.

When the plugin starts it writes `%AppData%\HtpcPlayer\bridge.json` with the port and token. The app reads that file every time it tries to connect, so **you never copy the token by hand**.

## First run (MusicBee mode)

1. Start **Lyra** and choose *Settings › Player and library › Who plays the music › MusicBee*.
2. Settings → **MusicBee** lets the app start MusicBee for you (minimized, hidden or normal). On first use it asks where `MusicBee.exe` is.
3. Play something in MusicBee. The **Now Playing** screen shows it within a second.
4. Press `F2` / Start for the main menu.

If the app says it cannot connect, see [Troubleshooting](troubleshooting.md).

## Update

Run the new installer over the old one; settings are kept. The plugin file is replaced too — close MusicBee first. The app tells you if the installed plugin is older than it needs.

## Uninstall

*Settings → Apps* (or Control Panel). The uninstaller removes the app and the plugin, and asks whether to delete your settings, covers and artist images (`%AppData%\HtpcPlayer`). The default answer is *No*.

## Manual install (without the installer)

Build or download the files (see [Building](building.md)): copy `mb_HtpcBridge.dll` into MusicBee's `Plugins` folder, and put the contents of the app folder anywhere you like; run `Lyra.exe`.

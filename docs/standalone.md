# The standalone player and the MusicBee mode

Lyra plays music in one of two ways (Settings › **Player and library** › *Who plays the music*):

- **Standalone** (the default): the player has its own engine and library. MusicBee doesn't need to be installed or open.
- **MusicBee**: MusicBee plays and owns the library. The player is the interface and talks to MusicBee through the HTPC Bridge plugin, as in 1.0.

Switching modes takes effect at once. The library reloads and the other engine takes over.

## What the standalone player does

- **Plays** through VLC, the same one the videos use. MP3, FLAC, M4A/ALAC/AAC, Ogg, Opus, WMA, WAV, AIFF, APE, WavPack, Musepack, DSF and the rest of what VLC plays are supported.
- **Queue:** play next, add to the end, reorder, remove and jump. Shuffle, repeat (all / one) and next/previous album work too. The queue, the song and the position come back when the app opens again.
- **Library:** artists, albums, tracks and playlists, with the same screens, sorting and search as before.
- **Ratings, favorites and ban** live in the library. The library also counts plays (past half a song) and skips, and keeps the last-played date and the date each song was added.
- **Lyrics** come from:
  - `.lrc`, `.elrc`, `.srt`, `.vtt` and `.txt` files next to the song;
  - the lyrics tag;
  - timed lyrics inside MP3s (SYLT).

  The lyrics sync tool saves `.lrc` files as before.
- **Covers** come from the picture inside the file. If there isn't one, the player uses a picture in the album's folder (`cover`, `folder`, `front`… or the biggest picture there). Artist pictures named `artist.jpg` in the album folder or the folder above it are used too.
- **The tag editor** writes the tags into the files with TagLib#, with backups and *Undo*. This includes the disc name, release type, media, label, mood and publisher.
- **Tag tools**: remove unwanted tags, tidy-ups, MusicBrainz lookups, renaming and moving files from a pattern, and a new music folder that does it all by itself. See [Tags and files](tagging.md).
  - Each of those extra fields is read from the names its format usually uses, and written back where the file already has it.
  - `tagFieldNames` in `config.json` sets your own names, for example `"release_type": "RELEASETYPE"`.
  - The cover search (iTunes, Deezer, MusicBrainz, TheAudioDB, Wikipedia) and *apply cover* work as before.
- If the playing song's file is busy when you save its tags, the library shows the new tags at once. The file is written when the song stops playing.
- **Sound** (*Settings › Player and library › Sound*, or the desktop settings' *Sound* tab): see [Sound](#sound) below.

**Sharing what's playing** (Settings › Player and library › *Share what's playing with Windows and other apps*, on by default): like MusicBee, the song (title, artist, album, cover, position) goes to the Windows media overlay, the lock screen, the keyboard's media keys and the apps that read Windows' "now playing". Play, pause, next, previous, stop and seeking work from there. Videos are shared too, in both modes; in the MusicBee mode MusicBee shares its own songs.

Not in the standalone player: crossfade (VLC 3 can't), scrobbling, and MusicBee's equalizer presets.

## Sound

*Settings › Player and library › Sound* (TV mode) or the desktop settings' **Sound** tab; changes apply a moment later (the song goes on where it was).

- **Output:** VLC's own (WASAPI, DirectSound or WaveOut: as before), or **the app's own output**: *WASAPI shared*, *WASAPI exclusive*, *ASIO*, *DirectSound*, *WaveOut*. VLC still decodes (and does the equalizer, ReplayGain and resampling); the app's output adds the rest below. *WASAPI exclusive* and *ASIO* take the device for the app alone (no other sound meanwhile; while paused it's let go, so a video has sound) and play each song at its own sample rate (the device switches with it).
- **Device:** Windows' default (it follows the default) or any device; ASIO: the driver.
- **Find the best ASIO settings** (ASIO only): asks the driver what it runs at and matches it — its own sample rate (no switching or resampling inside the driver), its sample size and a buffer a little over its own. Use it when ASIO crackles, plays at the wrong speed or sounds wrong. **Driver settings** opens the driver's own window (its buffer size).
- **Bits:** 16, 24 or 32 (floating point) to the device (app's own output). VLC 3 hands the decoded sound over at 16 bits; 24 and 32 keep the precision of the volume, fades and mix.
- **Sample rate:** *Automatic* (each song's own with exclusive / ASIO; the device's when shared) or fixed (44.1 to 192 kHz: everything resampled to it). **Resampling:** VLC's own, or SoX at quick / low / medium / high / very high quality.
- **Buffer:** how much sound is kept ahead (50 ms to 2 s): more avoids dropouts, less makes the controls answer sooner. **Load songs into memory:** each song read whole before it plays (a sleeping or network drive can't interrupt it).
- **Channels** (app's own output): automatic (the song's), stereo (multichannel mixed down) or mono. **Upmix:** stereo and mono songs over quad, 5.1 or 7.1 speakers.
- **Cross-fade** (app's own output): the next song starts while the one playing fades out (0.5 to 15 s); *Not inside an album* (an album's songs in order follow without a fade — live albums, albums that run together); *Cross-fade when skipping* (a short fade on Next). Without a cross-fade, songs follow without a gap.
- **ReplayGain:** off / by song / by album; a **boost** added to every song (ReplayGain levels are quiet), the level for **songs without ReplayGain tags**, **prevent clipping** (never louder than the song's peak allows).
- **Logarithmic volume:** the volume slider follows the ear (its middle sounds about half as loud).

The visualizer takes the app's own output's sound directly (an exclusive output never reaches Windows' mix, which it otherwise listens to).

## Music folders

Settings › Player and library › **Music folders** adds folders with the app's own folder browser. The library holds:

- MusicBee's songs (when imported);
- every song in those folders.

When the app opens (*Look for new music when the app opens*), or with *Look for new music now*, the player looks for:

- **new** songs in the folders;
- **changed** files, whose tags are read again (ratings, play counts and the other values the library keeps stay);
- **removed** files, which leave the library. This only happens when their drive is there, so a USB drive or network share that isn't connected doesn't empty the library.

## Bringing MusicBee's library in

The first time the standalone mode starts, it offers to:

- import MusicBee's library;
- choose music folders;
- keep using MusicBee (the MusicBee mode).

The import also runs any time from Settings › Player and library › *Import / sync from MusicBee now*. It brings in, for every song:

- all the tags MusicBee has (custom fields included, through the plugin);
- the rating;
- love/ban;
- play and skip counts;
- the last-played date and the date added.

It also brings in the playlists, auto playlists included, as they are at that moment.

### Where it reads MusicBee from

- **MusicBee's XML export** (the default). If MusicBee is open, the player reads MusicBee itself through the HTPC Bridge plugin, which is the most complete and current way. Otherwise it reads the iTunes-style XML file MusicBee keeps up to date.
  - To get the file, in MusicBee go to *Preferences → Library* and turn on the *iTunes XML* export.
  - The player finds the file in MusicBee's library folder by itself, or you can choose it (*MusicBee's XML export*).
  - The XML has the standard fields, ratings, love, counts and playlists, but not MusicBee's custom fields. Those still come from the files' own tags.
- **Open MusicBee hidden, sync, close it** (the alternative setting). MusicBee starts hidden, the player reads it through the plugin, and MusicBee closes again.
- **Sync once by opening MusicBee hidden** does that one time, without changing the setting.

The plugin's `export_library` command (plugin 2.0.0) sends everything. With an older plugin the player reads the basic fields (title, artist, album, album artist, year, genre, track and disc numbers, rating, love/ban, disc name, release type, media).

### Syncing on startup

With *Bring in what is new in MusicBee on startup* on (after one import), each start does three things:

- **New songs** in MusicBee come in.
- **Changes made in MusicBee** since the last sync are applied: tags, ratings, love, playlists. A value that MusicBee didn't change is left alone, so ratings and tag edits made in the player are kept.
- **Plays** made in MusicBee since the last sync are added to the player's counts.

Songs removed from MusicBee stay in the player's library. Remove them from disk, or stop scanning their folder, to drop them.

## Bringing other players' libraries in

*Settings › Player and library › Import from other players* reads what another player knows about your music. That covers ratings, loved songs, play and skip counts, the last time played, the date added, and the playlists. Songs are matched by their files: the tags are still read from the files, and songs that aren't on this computer are left out. Importing again later brings only what changed in that player since, so what you changed here stays.

| Player | What is read | Where it is found |
| --- | --- | --- |
| iTunes / Apple Music | its library XML | `Music\iTunes\iTunes Music Library.xml`; in Apple Music, *File › Library › Export Library…* and choose the file |
| MediaMonkey 4 and 5 | its database | `%AppData%\MediaMonkey\MM.DB`, `%AppData%\MediaMonkey5\MM5.DB` |
| Clementine | its database | `clementine.db` (in `.config\Clementine`) |
| Strawberry | its database | `strawberry.db` (in `%LocalAppData%\strawberry\strawberry`) |
| Kodi | its music database | `MyMusic…db` in Kodi's `userdata\Database` (songs on this computer or a share) |
| Jellyfin / Emby | the server, through its interface | its address, an API key (*Dashboard › API Keys*) and the user (empty: the first administrator) |
| Plex | the server, through its interface | its address and your X-Plex-Token |
| Any other player (foobar2000, Winamp, AIMP, VLC…) | playlist files | a folder you choose: each `.m3u`, `.m3u8`, `.pls` or `.xspf` becomes a playlist |

When a song's path isn't on this computer (a server's path, or a library from another computer), it is matched by its artist, title and album. A database is copied and read from the copy, so the player can stay open. When the library isn't where it usually is, the player asks you to choose its file (or folder).

## Backups

*Settings › Player and library › Backups* keeps copies of the library, so a mistake (a wrong import, categories that changed, a library file that got damaged) can be undone.

- **What a backup has:** the songs with their plays, skips, ratings, favorites, bans and dates; the playlists; the album and artist favorites and ratings; the soundtrack, franchise, composer and work details; the new music review; the queue; the romanizations and translations; and the settings. With *Pictures too*, also the artists' pictures, the kept covers and the soundtrack art (much bigger). The music files and their tags are not in it: they stay where they are.
- **When:** *Back up now*; by itself every day (the default) or every week, a few minutes after the app opens; and before importing MusicBee's or another player's library (*Back up before importing*, on). The quiet MusicBee sync when the app opens doesn't make one.
- **How many:** the newest automatic ones are kept (10 by default, *Automatic backups kept*). The ones you make by hand are never deleted by themselves.
- **Where:** `LibraryBackups` in the app's folder, or a folder you choose (*Backup folder*; another drive is safer). Each one is a `.zip` named by its date and why it was made, with a `backup.json` inside.
- **Restoring:** *Restore a backup…* lists them, newest first, with the number of songs and the size. Choose one, then *Restore the library* (your settings stay as they are) or *Restore the library and the settings*. It asks first. The library as it is now is backed up first (*Before a restore*), so you can go back. Then the app closes and opens again, and the backup is put back before anything is read.

## Where things are kept

`%AppData%\HtpcPlayer\library` holds:

- `tracks.json`: the library, with `tracks.json.bak` as the previous copy;
- `session.json`: the queue and the position;
- `backups\`: the tag editor's backups (to undo tag changes; not the library backups, which are in `LibraryBackups`).
- `new-music-done.txt`: the files the new music folder already took in.

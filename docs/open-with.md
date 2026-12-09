# Open with Lyra

Lyra can play music files straight from Windows Explorer, without opening its library first.

## In Explorer

The installer registers Lyra with Windows (for the current user only, no administrator needed):

- **Open with › Lyra** on any song (`.mp3`, `.flac`, `.m4a`, `.aac`, `.ogg`, `.opus`, `.wma`, `.wav`, `.aiff`, `.ape`,
  `.wv`, `.mpc`, `.dsf`) and on playlists (`.m3u`, `.m3u8`). *Choose another app › Always* makes it the default player.
- **Play with Lyra** and **Add to Lyra's queue** in the right-click menu of songs (on Windows 11, under *Show more
  options*).
- **Play with Lyra** on folders: every song in the folder and its sub-folders, in name order.

Several files selected together play as one list, in the order Explorer gives them. If Lyra is already open, they go to
it (in whichever mode it is in: TV, desktop or mini player); if it isn't, it starts and plays them once it's ready.

Songs outside your music folders play too: their tags and covers are read from the files. They are not added to the
library.

## From other programs

The same works from a script or a launcher: pass the files as arguments, see
[Command-line arguments](command-line.md#songs-folders-and-playlists).

## Removing it

Uninstalling Lyra removes all of these. To keep Lyra but not be offered it, open *Settings › Apps › Default apps* and
choose another player for those file types.

---
title: Listening
---
# Listening

## Stats

*Tools › Listening stats* is a full page: totals with the change from the period before, **top artists** (by album artist, with
their small romanization) and **top albums** with covers, months, when in the week you listen, and top songs. A song counts
when played past its half. The history is yours, on your computer.

## Last.fm

*Settings › Listening › Last.fm*: scrobbles, now playing, loved songs, and your history imported. It needs your own API key
and secret ([last.fm/api/account/create](https://www.last.fm/api/account/create)); the password is never kept, only the session
key Last.fm gives back, encrypted for your Windows user.

**Artist sent** picks what goes to Last.fm: the *song artist*, the *album artist* (it replaces the artist), or *both fields* (the song's artist, with the album artist as its own field; the default). **Composer as artist (classical)** sends a song of a folder set as Classical with its composer as the artist (a song without a composer is sent as usual). Both apply to scrobbles, "now playing" and loves.

## Discord Rich Presence

*Settings › Listening › Discord*: the song playing on your profile, with the album's cover (uploaded once to Imgur with your own
client ID; Deezer as the fallback). You need your own Discord application ID. The line is a **pattern** — `{albumartist} - {title}` by
default; the tags are `{albumartist} {artist} {title} {album} {year} {genre}`.

## Top-bar buttons

Beside the settings, the desktop top bar has:

- **Discord** and **Last.fm** switches: lit when on, dim when off; a click turns Discord presence or scrobbling on or off (the
  same as the switches in the settings).
- **Streaming buttons** (YouTube Music, Spotify...): each streaming service is a plugin of its own, a `.lyraplugin` file you install
  (double-click it, or drag it onto Lyra; they are on the project's releases page). A plugin's button appears beside the settings
  and opens the service's own web player as a tab of the desktop mode (a second click goes back to the library); sign in once, and
  browse, search and play there. What plays is shown by the whole app — the playback bar, Now playing, the mini player, the TV mode,
  the Windows media controls — and is sent to Last.fm (now playing, and a scrobble at half the song or four minutes), Discord, the
  listening stats and the control API; the app's own buttons and keys (play, pause, next, previous, seek, volume, mute) work the
  page. Starting a song from your library pauses the page. Remove the plugin (*Settings › Add-ons › Plugins*) to remove its button.
  Spotify's web player needs a Premium account. [How to write one](writing-plugins.md#streaming-plugins).

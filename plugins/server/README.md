# Media server for Lyra

A plugin for [Lyra](https://github.com/mltsky/Lyra-Atlas): your music library on your phone and other computers, at
home or away. It speaks the **Subsonic / OpenSubsonic API**, so it works with Subsonic apps (Symfonium, Feishin, DSub,
Substreamer, Tempo, play:Sub…), and serves Lyra's music videos and concerts and **Atlas' films and shows** to Lyra's
own apps through its own API.

Self-contained: nothing else to install. It runs while Lyra is open (and stops with it).

## Installing

1. Get `MediaServer-<version>.lyraplugin` and double-click it (or drag it onto Lyra). Lyra 2.38 or newer.
2. Lyra opens the server's window: allow it to run, choose a password (the user name is `lyra` unless you change it),
   then *Save and restart*. Windows asks once whether it may use the network: allow **private networks**.
3. In a Subsonic app, add a server with one of the addresses the window shows (`http://192.168.0.10:4040`), the user
   name and the password.

Desktop mode: *Tools › Media server*. TV mode: *Settings › Sharing and control › Media server*.

## Away from home

- **Tailscale (recommended):** install [Tailscale](https://tailscale.com) (free) on the PC and the phone, signed in to the
  same account. The window then shows a `100.x.x.x` address: use it from anywhere. Nothing is opened to the internet,
  and the default setting (*Home and Tailscale*) is enough.
- **A forwarded port:** forward the port (4040) in your router to this PC, set *Who can connect* to *Anyone with the
  password*, and use your internet address (a dynamic DNS name helps when it changes). Use a long password: the
  Subsonic API isn't encrypted (put a reverse proxy with HTTPS in front if you can).

## What it serves

- **Music:** artists, albums, songs, genres, Lyra's categories as music folders (Modern, Classical, Soundtracks), lists
  (newest, random, by year, by genre…), search (an empty search lists everything, for apps that sync), favorites and
  ratings (kept in Lyra, both ways), Lyra's playlists, covers (full resolution — the original file — or capped at 3000/1500/1000/600 px with
  *Album pictures*; smaller ones made for lists and kept), lyrics (synced, from the `.lrc`
  beside a song or its tags), downloads.
- **Converting:** when an app asks for a lower bit rate (mobile data) or another format, songs are converted with the
  VLC that comes with Lyra, to Opus (or MP3) — sent while they're made, and kept for next time (2 GB, the oldest go first).
- **Videos:** Lyra's music videos and concerts to Subsonic apps that play videos; those and Atlas' films, shows and
  anime to Lyra's apps (`/lyra/v1/videos`). Lyra Remote plays them on the phone: as they are when it can, or converted
  while they play (H.264 + AAC, 1080p/720p/480p) when it can't or you choose to save data. Files only: DVD folders and
  ISOs can't be streamed.

- **UPnP / DLNA (music only):** turn on *UPnP / DLNA* and the library shows up on TVs, AV receivers, network
  streamers and UPnP apps (BubbleUPnP, Kodi, foobar2000, VLC) on the home network: Artists, Albums, Genres and
  Categories, each album with its songs (original files, seekable) and cover. UPnP has no password, so it answers the
  home network and Tailscale only, whatever *Who can connect* says. (Windows Firewall must allow LyraServer on private
  networks: UDP 1900 for discovery, and the port.)

## Lyra's API

Same sign-in as Subsonic (`u` + `p`, or `u` + `t` + `s`; or `Authorization: Basic`). JSON.

| | |
|---|---|
| `GET /lyra/v1/info` | the server's name, version, what it has |
| `GET /lyra/v1/videos?library=music\|atlas&kind=&show=&query=&offset=&count=` | videos, briefly |
| `GET /lyra/v1/videos/{id}` | one video: its information, parts, linked songs |
| `GET /lyra/v1/videos/{id}/stream?part=0` | the file (ranges: seeking) |
| `GET /lyra/v1/videos/{id}/poster?size=600`, `/fanart?size=1280` | its pictures |

## Building

```powershell
powershell -ExecutionPolicy Bypass -File pack.ps1
```

Needs the .NET 8 SDK. Output: `artifacts\MediaServer-<version>.lyraplugin`. See `NOTICE.txt` for the libraries it uses.

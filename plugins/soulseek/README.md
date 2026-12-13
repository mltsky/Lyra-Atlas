# Soulseek for Lyra

A plugin for [Lyra](https://github.com/mltsky/Lyra-Atlas): search the Soulseek network, download albums straight into
Lyra's new-music review, and share your library while you're connected.

It's self-contained: there's nothing else to install (no Soulseek client, not even .NET), and nothing runs in the
background. Lyra starts the plugin's small program when you use it and stops it 10 minutes after you last did (or when
Lyra closes), unless you turn on *Stay connected*.

## Installing

1. Get `Soulseek-<version>.lyraplugin`.
2. Double-click it (or drag it onto Lyra's window, or *Settings › Add-ons › Install from a file*). Lyra 2.37 or newer.
3. Lyra opens **Find music**: allow the plugin to run, then type a Soulseek user name and password. A name nobody uses
   yet becomes your account the first time you connect.

## Using it

- **Desktop mode:** *Tools › Find music on Soulseek*, or **Find on Soulseek** in an album's or artist's menu (right-click).
  Results are sorted best first (a free slot, a short queue, speed), with their quality (FLAC 24/96, MP3 320...);
  *Lossless* and *Free slot* narrow them down. A click shows an album's files; **Download** takes the album (songs,
  covers, booklets, cue sheets and logs). The *Downloads* tab shows progress; *Retry* goes on from where it stopped.
- **TV mode:** *Settings › Tags and files › Open Soulseek*, or *Find on Soulseek* in an album's options.
- Finished albums are moved to your **new-music folder**, and Lyra's review opens with them (tags, covers, the
  category). Without a new-music folder (or with MusicBee as the player), they go to `Music\Soulseek`.

## Settings

| Setting | |
|---|---|
| User name, Password | your Soulseek account (the password is kept encrypted for your Windows user) |
| Share my library | others can find and download your library's songs while you're connected (on by default — many people only share with those who share) |
| Upload slots | how many people can download from you at once (3) |
| Port | the port others connect to (50300); forwarding it in your router makes transfers faster and more reliable |
| Stay connected | keeps Soulseek connected while Lyra is open, to keep sharing |

Shared files show up under names that don't reveal your folders (`Music\Artist\Album\01 Song.flac`), and only the
library's songs are shared: nothing else on the computer can be asked for. Phrases the Soulseek server asks clients to
leave out are left out.

## Building

```powershell
powershell -ExecutionPolicy Bypass -File pack.ps1
```

Needs the .NET 8 SDK and internet (NuGet, and the GPL's text). Output: `artifacts\Soulseek-<version>.lyraplugin` (a zip:
`plugin.json`, `bin\LyraSoulseek.exe`, this README and `LICENSE.txt`).

## License

GPL-3.0. The plugin uses [Soulseek.NET](https://github.com/jpdillingham/Soulseek.NET) (GPL-3.0); its source is this
folder. As Soulseek.NET's license asks, it signs in with a minor version of its own (3190).

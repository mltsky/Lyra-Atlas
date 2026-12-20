---
title: Add-ons
---
# Add-ons: themes, sound packs, icon packs and plugins

Everything you can add to Lyra lives in **Settings → Add-ons**.

| Kind | What it is | Where installed ones go |
|---|---|---|
| **Theme** | a folder with `theme.json` (colours, fonts, layout, effects) | `%AppData%\HtpcPlayer\Themes\<name>` |
| **Sound pack** | a folder with one sound per event (`move.wav`, `select.wav`, `back.wav`, `tab`, `toggle`, `open`, `close`, `error`, `success`, `startup`; wav / mp3 / flac…) | `%AppData%\HtpcPlayer\Sounds\<name>` |
| **Icon pack** | a folder with `icons.json` (see the built-in packs in the `Icons` folder) | `%AppData%\HtpcPlayer\Icons\<name>` |
| **Plugin** | a folder with `plugin.json` — adds actions to the option menus ([how to write one](writing-plugins.md)) | `%AppData%\HtpcPlayer\Plugins\<id>` |

The app comes with one sound pack, **modern**: soft tactile ticks for moving, small wooden-glass notes for choosing, airy swishes for opening and closing, a warm chord at startup. Its files are in the `Sounds\modern` folder next to the program, and `tools/make_sounds.py` in the source makes them. (The older synthesized packs, *crystal*, *soft*, *click*, *retro* and *subtle*, are gone; a setting or theme that names one uses *modern*.)

The streaming plugins (YouTube Music, Spotify) are separate `.lyraplugin` files, installed like Soulseek ([Listening](listening.md)). The YouTube music-video plugin comes with Lyra only; Atlas does not load it.

## Installing

- **Double-click a `.lyraplugin` file** (a plugin package, such as Soulseek), or drag it onto the player window.
- **Drag a `.zip` file or a folder onto the player window.** The kind is detected, and one zip may contain several add-ons (a theme plus its sounds, for example).
- Or **Settings → Add-ons → Install an add-on…** (a folder can be dragged onto the window).
- Installing something that already exists **updates** it.
- You get a short report of what was installed or skipped. A plugin that asks to run programs is installed *switched off for that permission* — see below.

Safety: zip files are unpacked into a temporary folder with path checks (no `..` tricks), size and file-count limits; nothing in an add-on runs code by itself.

## Managing

**Settings → Add-ons** lists everything in sections (Streaming, Plugins, Themes, Sound packs, Icon packs) with a status (in use, built-in, on/off). Pick one to:

- **Use** it (themes, sound packs, icon packs) or **switch it on/off** (plugins);
- switch individual **menu items** of a plugin on or off (Plugins → the plugin → *Menu items*);
- see **Details** (plugins: version, author, actions, permissions);
- **Delete** it, if you installed it — the folder is removed. If you also have a built-in one with the same name, the built-in comes back;
- **Hide** it, if it comes with the program (the install folder can be read-only, so built-in items are hidden instead of deleted). **Hidden (n)…** at the bottom of the list brings them back.

You cannot remove the last theme, or the base `material` icon pack. If the item in use is removed, the player falls back to another one.

The state (hidden items, disabled plugins, permissions) is kept in `%AppData%\HtpcPlayer\addons.json`. It lives in `%AppData%\HtpcPlayer`.

## Plugins in the menus

Plugin actions show up in:

- the **track / album / artist options** in the library (group *Plugins*), the queue screen and side queue panel, and the same menus in the mini player;
- the **Now Playing options** — press the *Options* button (Select / Share on a gamepad, `O` on the keyboard), or right-click the cover or title.

A plugin that wants to run programs must be allowed once: **Plugins → the plugin → Allow running programs**.

The player includes one plugin, **YouTube music video**: *Watch music video (in the player)* plays the music video of the track inside the player (WebView2), and *Search on YouTube (browser)* opens the search in your browser. Details in [Writing plugins](writing-plugins.md#video-playback).

### Finding the right music video

*Watch music video* searches YouTube without opening a page and scores every result instead of playing the first one (Settings › Add-ons › Video › *Find the right music video*, on by default):

- **For it:** the song's title and the artist in the video's title; the artist's own channel, a VEVO channel or YouTube's official-artist badge; "official video", "music video", "MV"; a length close to the song's; YouTube's own order and the views count a little.
- **Against it:** live versions, covers, lyric videos, reactions, karaoke and instrumentals, remixes, nightcore / sped-up / slowed edits, teasers, fancams and dance practices, tutorials, full albums and compilations, and "Topic" channels (a still picture with the audio). A word doesn't count against a video when the song itself has it ("Live Forever", "Remix" in the song's title).

When the best one is clearly ahead it just plays. Otherwise the best **3** are shown to choose from (← → and Enter, or a click); after 12 seconds the first one plays. The video you choose, or the one you switch to with L1/R1 and keep watching for 30 seconds, plays right away for that song next time (*Remember the chosen video*; *Forget the chosen videos* clears them). They're kept in `youtube-picks.json` in the app's data folder.

A video that refuses the embedded player (some labels' videos) plays in YouTube's TV app instead; the bar's *YouTube TV app* button does the same for any video, *Embedded player* goes back.

### YouTube's TV app

**YouTube** in the main menu (Settings › Main menu › *Show "YouTube"*), the desktop mode's tools (⚒) and Settings › Add-ons › Video open the YouTube that consoles and smart TVs have (youtube.com/tv), made for the controller: the same identity the open-source VacuumTube uses lets it open outside a TV. Sign in the TV way (a code on youtube.com/activate) and cast to it from the YouTube app on your phone. The controller drives it with the console's own buttons; with the keyboard, the arrows, Enter and Esc. **Start** closes it (or YouTube's own *Exit*; with the mouse, the close button that shows when the pointer is at the top). Ads are taken out (*No ads in YouTube's TV app*, on by default). Opened from the desktop mode, it plays in the TV window and the desktop comes back when it closes.

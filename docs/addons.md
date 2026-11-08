---
title: Add-ons
---
# Add-ons: themes, sound packs, icon packs and plugins

Everything you can add to HTPC Player lives in **Settings → Add-ons**.

| Kind | What it is | Where installed ones go |
|---|---|---|
| **Theme** | a folder with `theme.json` (colours, fonts, layout, effects) | `%AppData%\HtpcPlayer\Themes\<name>` |
| **Sound pack** | a folder with one sound per event (`move.wav`, `select.wav`, `back.wav`, `tab`, `toggle`, `open`, `close`, `error`, `success`, `startup`; wav / mp3 / flac…) | `%AppData%\HtpcPlayer\Sounds\<name>` |
| **Icon pack** | a folder with `icons.json` (see the built-in packs in the `Icons` folder) | `%AppData%\HtpcPlayer\Icons\<name>` |
| **Plugin** | a folder with `plugin.json` — adds actions to the option menus ([how to write one](writing-plugins.md)) | `%AppData%\HtpcPlayer\Plugins\<id>` |

## Installing

- **Drag a `.zip` file or a folder onto the player window.** The kind is detected, and one zip may contain several add-ons (a theme plus its sounds, for example).
- Or **Settings → Add-ons → Install from a .zip file… / Install from a folder…**.
- Installing something that already exists **updates** it.
- You get a short report of what was installed or skipped. A plugin that asks to run programs is installed *switched off for that permission* — see below.

Safety: zip files are unpacked into a temporary folder with path checks (no `..` tricks), size and file-count limits; nothing in an add-on runs code by itself.

## Managing

**Settings → Add-ons → Themes / Sound packs / Icon packs / Plugins** lists everything with a status (in use, built-in, on/off). Pick one to:

- **Use** it (themes, sound packs, icon packs) or **switch it on/off** (plugins);
- switch individual **menu items** of a plugin on or off (Plugins → the plugin → *Menu items*);
- see **Details** (plugins: version, author, actions, permissions);
- **Delete** it, if you installed it — the folder is removed. If you also have a built-in one with the same name, the built-in comes back;
- **Hide** it, if it comes with the program (the install folder can be read-only, so built-in items are hidden instead of deleted). **Hidden (n)…** at the bottom of the list brings them back.

You cannot remove the last theme, or the base `material` icon pack. If the item in use is removed, the player falls back to another one.

The state (hidden items, disabled plugins, permissions) is kept in `%AppData%\HtpcPlayer\addons.json`. **Open the add-ons folder** takes you to `%AppData%\HtpcPlayer`.

## Plugins in the menus

Plugin actions show up in:

- the **track / album / artist options** in the library (group *Plugins*), the queue screen and side queue panel, and the same menus in the mini player;
- the **Now Playing options** — press the *Options* button (Select / Share on a gamepad, `O` on the keyboard), or right-click the cover or title.

A plugin that wants to run programs must be allowed once: **Plugins → the plugin → Allow running programs**.

The player includes one plugin, **YouTube music video**: *Watch music video (in the player)* plays the music video of the track inside the player (WebView2), and *Search on YouTube (browser)* opens the search in your browser. Details in [Writing plugins](writing-plugins.md#video-playback).

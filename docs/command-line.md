# Command-line arguments

These work the same for **Lyra** (`Lyra.exe`) and **Atlas** (`Atlas.exe`). Both programs are in the install folder, usually `%LocalAppData%\Programs\HtpcPlayer\`.

**How it works.** Each app runs only once. If it is closed, starting it with an argument opens it and does what the argument asks. If it is already open, running the program again hands the arguments to the open one, and the new process exits at once. So the same command is used for both cases.

Several arguments can be given at once, for example `--mini --topmost=on`. Settings arguments (`--mini-pos`, `--topmost`, `--all-desktops`) are applied first, then the actions. Values may be quoted: `--search="Against the Current"`.

## The main window

| Argument | What it does |
|---|---|
| `--show`, `--show-main`, `--main` | Shows the main window: restores it from the tray or the taskbar and brings it to the front. |
| `--hide`, `--hide-main` | Hides the main window to the tray. |
| `--toggle-main` | Hides it if it is shown, shows it otherwise. |
| `--desktop`, `--show-desktop` | Opens the [desktop mode](desktop-mode.md) (the window for the mouse) in place of the main window and the mini player. |
| `--toggle-desktop` | Opens the desktop mode, or goes back to the main window if it is open. |
| `--desktop-view=library\|nowplaying` | Opens the desktop mode on that view. |
| `--desktop-search="text"` | Opens the desktop mode's library and searches. |
| `--desktop-look=app\|dark\|light` | The desktop mode's look (saved). |
| `--desktop-queue=on\|off\|toggle` | Shows or hides the side panel in the view shown. |
| `--main-here`, `--bring-main` | Brings the main window to the virtual desktop being shown (Win+Tab), and shows it. |
| `--tray`, `--hidden`, `--minimized`, `--start-hidden` | **First start:** opens hidden in the tray, with no window and no splash screen. **Already open:** the same as `--hide`. *Settings › General › Start hidden in the tray* does this on every start. `--show` (or a mini player argument) overrides it. |
| `--exit`, `--quit` | Closes the app (when it is already open). |

## The mini player

| Argument | What it does |
|---|---|
| `--mini`, `--show-mini` | Opens the mini player. |
| `--hide-mini` | Closes the mini player. |
| `--toggle-mini` | Opens it if it is closed, closes it otherwise. |
| `--mini-nofocus` | Opens the mini player without taking the keyboard: it shows above the other windows, but the game or app in front keeps the keyboard and the controller. |
| `--no-focus` | Added to `--mini`, `--toggle-mini`, `--mini-here` or `--mini-only`: the same, without taking the keyboard. *Settings › Mini player › Behavior › Open without taking focus* makes it the rule for every opening from outside (command line and control API). |
| `--mini-here`, `--bring-mini` | Brings the mini player to the virtual desktop being shown, and opens it if it was closed. |
| `--mini-only` | Opens the mini player. On the first start, the main window starts minimized, or hidden with *Hide the main player in mini mode*. |
| `--search="text"` | Lyra: opens the mini player's library with that search. |
| `--mini-pos=X,Y` | Puts the card's top-left corner at X, Y. These are screen units with Windows' scaling already taken into account. |
| `--mini-size=N` | The mini player's size: `1` or `100%` is normal, `1.5` or `150%` is bigger. It grows or shrinks around the chosen pivot (*Settings › Mini player › Window*). |
| `--topmost=on\|off\|toggle` | Keeps the mini player above other windows, or not. |
| `--all-desktops=on\|off\|toggle` | The mini player on every virtual desktop, or not. `--all-desktops` alone means on. It is saved, the same as *Settings › Mini player › Window › On every desktop*. |

## Playback

| Argument | What it does |
|---|---|
| `--play-pause` | Plays or pauses. |
| `--next` | Next song, or the video's next chapter. |
| `--previous`, `--prev` | Previous song, or the video's previous chapter. |

## Songs, folders and playlists

Anything on the command line that isn't an option is opened: songs play (in place of the queue), a folder plays every
song in it and its sub-folders (in name order), an `.m3u` / `.m3u8` plays its songs. This is what Explorer's **Open with ›
Lyra**, **Play with Lyra** and **Add to Lyra's queue** do (the installer adds them; see
[Open with Lyra](open-with.md)).

| Argument | What it does |
|---|---|
| `"D:\Music\song.flac" "D:\Music\other.mp3"` | Plays these songs. Several Lyras started at once (Explorer starts one per file) hand theirs to the first, and they play as one list |
| `--enqueue <files>` | Adds them to the end of the queue instead |
| `--quick-search` | Opens the [quick search](quick-search.md) bar over everything |

## Examples

```powershell
$app = "$env:LOCALAPPDATA\Programs\HtpcPlayer"
& "$app\Lyra.exe" --tray                    # at sign-in: hidden in the tray
& "$app\Lyra.exe" --mini-here               # the mini player, on this desktop
& "$app\Atlas.exe" --main-here               # Atlas's window, on this desktop
& "$app\Lyra.exe" --mini --mini-size=120%   # a bigger mini player
& "$app\Atlas.exe" --exit
```

## Without starting a process

Each app also listens on a named pipe:

| App | Pipe |
|---|---|
| Lyra | `\\.\pipe\HtpcPlayer.Commands` |
| Atlas | `\\.\pipe\HtpcMovies.Commands` |

Write one UTF-8 line that holds the arguments, separated by the character U+001F.

The control API (`http://127.0.0.1:8975/api` and `:8976/api`) can do the same over HTTP: see [control-api.md](control-api.md) and [integration.md](integration.md).

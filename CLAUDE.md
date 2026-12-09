# CLAUDE.md — working on Lyra & Atlas

Read this before adding or changing anything. Keep it current: when a new rule or pattern appears, add it here (or in
`docs/design-conventions.md` for the visual rules) in the same delivery. The project's state and queue are in `Context.md`.

## What this is

- **Lyra** (music) and **Atlas** (films and shows) are one WPF .NET 8 program (`app/HtpcPlayer.csproj`), built twice:
  `Lyra.exe`, and `Atlas.exe` with `MOVIES` defined. `AppMode.Name` / `AppMode.Movies` tell them apart.
- **Modes:** TV mode (the main window, controller-first, `Screens/*`), desktop mode (`Controls/Desktop/*`, mouse-first,
  its own window), mini player (`Controls/Mini*`). Most features exist in all three; when one is added to a mode, check
  whether it belongs in the others too.
- **The engine:** `Core/Local/LocalBridge*.cs` (in-process, the app's own player: LibVLC + NAudio, tags, library, the
  new-music folder, organizing, MusicBrainz, lyrics...). The UI talks to it by JSON commands (`client.Send(new { cmd = ... })`)
  and gets events back. The MusicBee plugin (`plugin/`) answers the same commands when MusicBee is the player.
- **Shared video code:** `shared/Video` (library, player view, menus) used by both apps.
- **Android remote:** a separate repo, `htpc-remote` (Kotlin, Compose), package `com.htpcplayer.remote`, app name
  "Lyra Remote". It talks to the PC through `MainWindow.PhoneRemote.cs`.
- Internal names stay as they were (namespaces `HtpcPlayer`, settings in `%AppData%\HtpcPlayer` / `HtpcMovies`,
  `mb_HtpcBridge.dll`): only what users see is Lyra / Atlas.

## Workflow

- The person builds on Windows (`build.ps1`; Android: `.\gradlew assembleDebug`) and sends build logs, `trace.log` and
  `crash.log` (`%AppData%\HtpcPlayer`). Code can't be compiled here: check brace balance (`bal.py`) and read the code
  around every change; name clashes (a local named like one in an enclosing scope, CS0136) and missing members are the
  usual build errors.
- **Every PC delivery bumps the version** in: `app/MainWindow.xaml.cs` (`BuildId`), `app/Core/Local/LocalBridge.cs`
  (`EngineVersion`), `build.ps1` (`$Version`), `plugin/Plugin.cs` (`plugin_version`), `installer/HtpcPlayer.iss`
  (`AppVersion`), `<Version>` in `app/HtpcPlayer.csproj` and `plugin/HtpcBridge.csproj` (TagLibSharp stays 2.3.0).
  `CHANGELOG.md` gets a new `## x (unreleased)` section; the previous one loses "(unreleased)".
- Android: `versionCode` / `versionName` in `app/build.gradle.kts`, and a section in `app/src/main/assets/changelog.md`.
- Big requests go in **batches** (easy first, complex last), each delivered and built before the next.
- Docs (`docs/*.md`, README) are updated with the features they describe.

## Code conventions

- **Translations:** every text the user sees is a key in `app/Languages/{en,pt-BR,es}.json` (edited with Python's json,
  `indent=2, ensure_ascii=False`, trailing newline). TV settings rows: the label key, and `<key>.help` for its help.
  Desktop settings: their own `desktop.set_x` and `desktop.set_x_help` keys. Android strings go through the
  `upd_strings` script and `android_strings.py`.
- **Every setting has help text**, and every desktop option is reachable inside the desktop mode (its settings card, or
  the *More* tab, which mirrors the TV settings' non-TV categories).
- Settings live in `Core/AppConfig.cs` (with a `/// <summary>` saying what each does); `config.Save()` after a change.
- Comments say *why*, in plain words. New code is in English; older comments may be Portuguese.
- UI work stays on the dispatcher thread: events from the engine or the library may come from other threads
  (`Dispatcher.BeginInvoke`). Long work goes to `Task.Run`, results posted back.
- Anything that can fail at runtime in a callback (audio, VLC, file I/O) is caught and noted with `CrashLog.Mark` —
  never let an exception escape a native callback.
- No packages that need a license key to build (ImageSharp 3.2+/4.x was dropped for this); pictures go through
  `Core/SafeDecoder.cs` (WIC).
- Files the person owns are never deleted without asking; the engine moves refused things to a `_Refused` folder or the
  Recycle Bin, per setting.

## Design (see docs/design-conventions.md for the full list)

- Colors come from the theme (text / secondary / dim, the accent for the cursor and selection, the category color for
  "where you are"). Never hard-coded greys.
- Desktop mode: rounded, mouse-first; frosted menus (`DeskMenu`), round switches and choices, thin scroll bars,
  `DeskPrompt` for typing a name, no Windows-style tooltips on covers.
- Mini player: compact, everything reachable by keys and controller too.
- Animations are short (150–350 ms), eased, and never block input.
- Names in other scripts can show their romanization (small, after the name, dimmer) wherever names appear.

## Features: where things are

- Library model and queries: `Core/LibraryService.cs`, `Core/LibraryModels.cs`. Tags: `Core/Local/TagIO.cs`.
- Folder patterns (organizing): `Core/Local/TagTools.cs` (fields like `%soundtrackkind%`), per-category defaults in
  `LocalBridge.Categories.cs`.
- Genres and sub-genres: `Core/GenreTree.cs` (guessed parents, `AppConfig.GenreParents` for the person's own).
- Covers: `Core/CoverCache.cs`, `Core/Local/CoverFinder.cs`, `Core/Local/LocalCoverSearch.cs`.
- Booklets: `Core/Booklets.cs` (finding them), `LocalBridge.Booklets.cs` (Cover Art Archive).
- Romanization: `Core/Romanizer.cs`, shown with `Controls/NameText.cs`.

## UI rules (from the user)

- **Option names:** simple, compact, professional. Name the area, not a sentence: "Actions on Import", not "Do this
  when adding files". Help text explains; the label stays short.
- **Animated transitions everywhere:** tabs, pages, panels opening and closing, lists changing, drill-downs — nothing
  just snaps into place.
- **Fades at the top and bottom** of every scrolling list or panel (no hard cuts).

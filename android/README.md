# Lyra Remote (Android)

*Formerly HTPC Remote.* The remote for Lyra (music) and Atlas (films and shows) on the PC.

A remote for Lyra, first laid out like its mini player (that layout is kept as *Mini*, in *Settings › Look › Layout*). It controls the PC and saves files to the phone. The music on the phone plays in your own player (BlackPlayer, for example).

- **Now playing:** cover, song, bar, the six buttons (shuffle, previous, play/pause, next, repeat, favorite), rating, volume. Swipe the cover to skip. Tap it for the lyrics.
- **Lyrics:** a page of its own. Synced lyrics follow the song, and a tap on a line goes there. The text size is at the top. The screen stays on. The ✎ edits them (with *Stamp the time* to sync by ear) and saves them on the PC (Lyra 2.34 or later).
- **Library:** Modern · Classical · Soundtracks, then Artists (Composers, Franchises) · Albums · Songs, and the search (music or lyrics). Albums and artists have their own pages.
- **Queue** and **Playlists.**
- **Downloads:** albums, artists, playlists or songs go into a folder you choose, with the PC's folders (`Music/Artist/Album/01 Song.flac`), their `.lrc` and pictures, and a `.m3u8` for playlists. A download that stopped goes on from where it was.
- **Settings:** the computer, downloads, lyrics, look and feel — a **light or dark theme** (or as the phone is set). Each one says what it does.

## Needs

- Lyra **2.0.37 or later** on the PC (2.34 or later to edit lyrics) (older versions work, without some features), with *Settings › Player and library › Sharing and control › Phone remote* on.
- Android 8.0 or later, on the same Wi-Fi as the PC.

## Built with Lyra

This folder is part of Lyra's repository: `build.ps1` builds the APK (with Java 17 and the Android SDK) and bundles it
with the app, which offers it to phones at `http://<PC>:8977/app`.

## Build it in Android Studio

1. Unzip this folder and choose **File › Open** on it (the folder with `settings.gradle.kts`).
2. Wait for the Gradle sync. The first time, it downloads Gradle and the libraries.
   - If Android Studio offers to update the Android Gradle Plugin, you can say no. The project's versions work as they are.
3. To put it on your phone:
   - **With a cable:** turn on USB debugging on the phone (*Developer options*), plug it in, pick it at the top, and press ▶ Run.
   - **As an APK:** **Build › Build App Bundle(s) / APK(s) › Build APK(s)**. The APK is `app/build/outputs/apk/debug/app-debug.apk`. Copy it to the phone and open it to install.
   - The *release* APK (`./gradlew assembleRelease`) is signed with the same debug key, so it installs the same way.

## Build it on GitHub

Lyra's release workflow builds the APK and attaches `Lyra-Remote.apk` to each release.

## Pairing

1. On the PC: *Phone remote* on, then *Pair a phone…*. It shows a 6-digit code for 5 minutes.
2. On the phone: the app looks for the PC on the network. Pick it (or type the address the PC shows), type the code and tap *Pair*.

If the PC isn't found, check two things on the PC. Windows must allow the app on private networks (it asks the first time). Your Wi-Fi must be set as a *private* network.

## How it talks to the PC

Over the PC's phone API (HTTP on port 8977, UDP 8978 to find it): see `docs/control-api.md › Phone remote` in HTPC Player.

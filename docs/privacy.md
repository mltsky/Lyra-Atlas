# Privacy and network use

HTPC Player has no accounts, no analytics and no telemetry. The app and the plugin talk to each other **only on your own computer** (`127.0.0.1`).

It contacts the internet only for the features below, and only when you use them:

| Feature | Service | What is sent |
|---|---|---|
| Artist photo, fan art, biography | TheAudioDB; Deezer and Wikipedia as backups | The artist name (and the app language) |
| Artist image gallery | TheAudioDB, Deezer | The artist name. Images are then saved locally |
| Cover search (tag editor) | iTunes, Deezer, MusicBrainz / Cover Art Archive (via the plugin) | The artist and album you search for |
| Romanization online lookup (optional) | Google Translate web endpoint | The text of the names/lyrics lines being romanized — switch it off in *Lyrics → Romanization* |
| Lyrics | Downloaded by MusicBee itself, not by this app | — |

Your settings, favorites and caches are stored in `%AppData%\HtpcPlayer`. Deleting that folder (or accepting the question at uninstall) removes them.

## Videos (plugins)

When you use a plugin action that plays a video inside the player (for example *Watch music video*), the player loads YouTube in an embedded browser (Microsoft WebView2). YouTube then sees the request like any browser; the search text (artist and title) is sent to YouTube. The browser keeps its cookies and cache in `%AppData%\HtpcPlayer\WebView2` — delete that folder to clear them. Nothing is loaded from YouTube unless you start such an action.

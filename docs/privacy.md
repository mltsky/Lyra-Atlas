# Privacy and network use

Lyra has no accounts, no analytics and no telemetry. The app and the plugin talk to each other **only on your own computer** (`127.0.0.1`).

It contacts the internet only for the features below, and only when you use them:

| Feature | Service | What is sent |
|---|---|---|
| Artist photo, fan art, biography | TheAudioDB; Deezer and Wikipedia as backups. Choosing a picture by hand also searches Apple Music (iTunes), Fanart.tv, Discogs, Kpop Wiki, J-Pop Wiki and generasia | The artist name (and the app language) |
| Artist image gallery | TheAudioDB, Deezer | The artist name. Images are then saved locally |
| Cover search (tag editor) | iTunes, Deezer, MusicBrainz / Cover Art Archive (via the plugin) | The artist and album you search for |
| MusicBrainz lookup and the new music folder's lookups (Tags and files) | MusicBrainz (musicbrainz.org), Cover Art Archive | The album artist and album of the songs looked up, then the chosen release's ID; at most one request a second. Off unless you look something up, or turn on the new music folder with its MusicBrainz lookup |
| Composer years (Classical category) | MusicBrainz (musicbrainz.org) | The composer's name, once per composer; kept in `composers.json`. Only when the Classical category's Composers tab is shown |
| Works' details (Classical category; *Work details*, on) | MusicBrainz, Wikidata (wikidata.org), Wikipedia | The composer and the work's title (MusicBrainz), then the work's Wikidata item and its Wikipedia article's title; once per work, kept in `works.json` |
| What soundtracks are for (*Look up soundtracks*, on) | The sites turned on in *Soundtrack sources*, in their order. Games: IGDB and Twitch (with your client ID), RAWG (with a key), ScreenScraper (with developer credentials, and your account if typed in), Steam's store. Movies and shows: TMDB, TheTVDB, OMDb (with keys), TVmaze. Anime: AniList, Jikan (MyAnimeList). Wikipedia and Wikidata for all | The name read from each soundtrack album ("Final Fantasy VII"), once per album, then a franchise's name, once. The LaunchBox database is searched on your computer, so nothing is sent |
| Soundtrack art (*Download art*, on, *Change pictures…* and *Find the right game…*) | The same sites' image servers, plus SteamGridDB (with your key), Fanart.tv (with a key, by the TMDB or TheTVDB id), iTunes, IMDb, GameTDB (art.gametdb.com) and LaunchBox's (images.launchbox-app.com) | The title's name to the sites that search; for pictures, only their address. Pictures are downloaded into `soundtrack_art`, and with *Keep details in: Album folders* copied beside the songs (`soundtrack-cover.jpg`…) |
| LaunchBox database (*Soundtrack sources › LaunchBox database*, only when you press A) | gamesdb.launchbox-app.com | Nothing: the whole database is downloaded (a large file) and only names, years and picture names are kept |
| GameTDB title lists (GameTDB on, used the first time) | gametdb.com | Nothing: six small title lists (Wii and GameCube, Wii U, Switch, 3DS, DS, PS3), again after a month |
| Other sources in the review (only when you choose them) | VGMdb (through vgmdb.info), Discogs (api.discogs.com) | The album you search for (Discogs: with your token), then the chosen release's ID; its cover is downloaded |
| Translated names (Tags and files, only when a translated form is chosen or used in a file-name pattern) | Google Translate web endpoint | The names being translated (once per name and language; kept in `translations.json`) |
| Lyrics from the internet (Lyra; on by default for songs that play without lyrics) | LRCLIB, NetEase Cloud Music, Musixmatch, QQ Music, Kugou, Megalobiz, Genius, lyrics.ovh (the ones you leave on) | The song's title, artist, album and length |
| Sharing lyrics on LRCLIB (only when you choose it for a song) | LRCLIB | The song's title, artist, album, length and lyrics, published for everyone |
| Romanization online lookup (optional) | Google Translate web endpoint | The text of the names/lyrics lines being romanized — switch it off in *Lyrics → Romanization* |
| Lyrics | Downloaded by MusicBee itself, not by this app | — |
| Import from Jellyfin / Emby or Plex (*Import from other players*, only when you start it) | Your own server, at the address you typed | Your API key or X-Plex-Token; the server answers with your songs' plays, favorites, ratings and playlists |

**Phone remote** (*Sharing and control › Phone remote*, off by default): when it is on, the app listens on your home network (TCP 8977, and UDP 8978 so the phone can find it). Only phones paired with a code shown on screen get in. Each one has its own key, and only a hash of it is kept, in `config.json`. Paired phones can see your library, covers and lyrics, control playback and download library songs with the files beside them. Nothing goes to the internet. Traffic on the home network is not encrypted (plain HTTP), so use it on networks you trust.

Library backups (*Player and library › Backups*) are made on your computer, in `%AppData%\HtpcPlayer\LibraryBackups` or the folder you choose; nothing is uploaded.

Your settings, favorites and caches are stored in `%AppData%\HtpcPlayer`. Deleting that folder (or accepting the question at uninstall) removes them.

## Videos (plugins)

When you use a plugin action that plays a video inside the player (for example *Watch music video*), the player loads YouTube in an embedded browser (Microsoft WebView2). YouTube then sees the request like any browser; the search text (artist and title) is sent to YouTube. The browser keeps its cookies and cache in `%AppData%\HtpcPlayer\WebView2` — delete that folder to clear them. To find the music video, the search page itself is also read directly (the same search text). YouTube's TV app (*YouTube* in the main menu) loads youtube.com/tv in the same embedded browser, presenting itself as a TV app; your YouTube sign-in there is kept with the browser's cookies. The videos you chose for songs are kept only on your PC (`youtube-picks.json`). Nothing is loaded from YouTube unless you start such an action.

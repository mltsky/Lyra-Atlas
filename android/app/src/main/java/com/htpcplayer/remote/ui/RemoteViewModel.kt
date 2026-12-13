package com.htpcplayer.remote.ui

import android.app.Application
import android.os.Build
import android.os.SystemClock
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.htpcplayer.remote.R
import com.htpcplayer.remote.RemoteApp
import com.htpcplayer.remote.data.FoundPc
import com.htpcplayer.remote.data.LibraryIndex
import com.htpcplayer.remote.data.LyricsDoc
import com.htpcplayer.remote.data.PlayerState
import com.htpcplayer.remote.data.Playlist
import com.htpcplayer.remote.data.QueuePage
import com.htpcplayer.remote.data.Track
import com.htpcplayer.remote.download.Downloads
import com.htpcplayer.remote.net.ApiException
import com.htpcplayer.remote.net.Discovery
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/** The pages, like the mini player's (it starts on Now playing; the menu is a page too). */
sealed interface Page {
    data object NowPlaying : Page
    data object Menu : Page
    data object Library : Page
    data class Artist(val category: String, val name: String) : Page
    data class Album(val category: String, val key: String) : Page
    data object Queue : Page
    data object Playlists : Page
    data class PlaylistPage(val url: String, val name: String) : Page
    data object Lyrics : Page
    data object Videos : Page
    /** An artist's (or a show's) videos in one of the Videos page's tabs. */
    data class VideoGroup(val tab: String, val name: String) : Page
    /** Videos joined into one entry (a set: the discs of one DVD). */
    data class VideoSet(val tab: String, val group: String, val name: String) : Page
    /** The media server's videos, watched on the phone (Atlas' films and shows, Lyra's music videos). */
    data object PhoneVideos : Page
    /** A show's episodes (an artist's videos) on that page. */
    data class PhoneVideoGroup(val tab: String, val name: String) : Page
    data object Downloads : Page
    data object Settings : Page
    data class SettingsSection(val id: String) : Page
}

enum class Link { Connecting, Online, Offline, Unpaired }

class RemoteViewModel(application: Application) : AndroidViewModel(application) {
    private val app = application as RemoteApp
    val prefs = app.prefs
    val api = app.api

    // ---- pages (the first one: Now playing or the menu, in the settings)
    private val rootPage: Page get() = if (prefs.startPage == "menu") Page.Menu else Page.NowPlaying
    val stack = mutableStateListOf<Page>(if (app.prefs.startPage == "menu") Page.Menu else Page.NowPlaying)
    val page: Page get() = stack.last()

    /** How the next page comes in: "" (a fade) or "fromLeft" (slides in from the left: the library's swipe to the menu). */
    var motion by mutableStateOf("")
        private set

    // ---- "What's new" (a card over everything)
    /** The card shown: from which version (null: just this version's notes, from the settings) and the versions' notes. */
    data class WhatsNew(val from: String?, val current: String, val releases: List<com.htpcplayer.remote.data.ChangelogRelease>)
    var whatsNew by mutableStateOf<WhatsNew?>(null)

    /** Once at the start: after an update, the notes since the version used before (a first install: nothing). */
    fun checkWhatsNew() {
        val current = appVersion()
        if (current.isEmpty()) return
        val seen = prefs.lastSeenVersion
        if (seen == current) return
        prefs.lastSeenVersion = current
        if (!prefs.showWhatsNew) return
        if (seen.isEmpty()) {
            // before 2.2 nothing was remembered: someone already paired had an older version (its own notes only)
            if (!prefs.paired) return
            val mine = com.htpcplayer.remote.data.Changelog.latest(app, current, 1)
            if (mine.isNotEmpty()) whatsNew = WhatsNew(null, current, mine)
            return
        }
        val list = com.htpcplayer.remote.data.Changelog.since(app, seen, current)
        if (list.isNotEmpty()) whatsNew = WhatsNew(seen, current, list)
    }

    /** The latest versions' notes (Settings › About). */
    fun showWhatsNew() {
        val current = appVersion()
        whatsNew = WhatsNew(null, current, com.htpcplayer.remote.data.Changelog.latest(app, current))
    }

    private fun appVersion(): String =
        runCatching { app.packageManager.getPackageInfo(app.packageName, 0).versionName }.getOrNull().orEmpty()

    fun go(p: Page) {
        motion = ""
        if (stack.last() == p) return
        if (p == rootPage) {
            home()
            return
        }
        if (p == Page.NowPlaying) {
            nowPlaying()
            return
        }
        stack.add(p)
    }

    /** The menu, sliding in from the left: back to it if it is in the history, else opened. */
    fun toMenu() {
        val at = stack.lastIndexOf(Page.Menu)
        if (at >= 0) {
            while (stack.size > at + 1) stack.removeAt(stack.lastIndex)
        } else {
            go(Page.Menu)
        }
        motion = "fromLeft"
    }

    fun back(): Boolean {
        motion = ""
        if (whatsNew != null) {
            whatsNew = null
            return true
        }
        // on the first page (the one chosen in the settings now, wherever it is in the history), one press leaves:
        // the history kept from before the first page was changed in the settings no longer holds it back
        if (stack.size <= 1 || page == rootPage) return false
        stack.removeAt(stack.lastIndex)
        if (page == rootPage && stack.size > 1) {
            stack.clear()
            stack.add(rootPage)
        }
        return true
    }

    /** Back to the first page. */
    fun home() {
        motion = ""
        stack.clear()
        stack.add(rootPage)
    }

    /** Now playing, over the menu when the menu is the first page. */
    fun nowPlaying() {
        home()
        if (rootPage != Page.NowPlaying) stack.add(Page.NowPlaying)
    }

    // ---- the link with the PC
    private val _link = MutableStateFlow(if (prefs.paired) Link.Connecting else Link.Unpaired)
    val link: StateFlow<Link> = _link.asStateFlow()
    private val _linkError = MutableStateFlow("")
    val linkError: StateFlow<String> = _linkError.asStateFlow()

    private val _player = MutableStateFlow(PlayerState())
    val player: StateFlow<PlayerState> = _player.asStateFlow()

    /**
     * Only the song playing (not its position, volume...): the pages that only mark it, and the app's background and
     * accent, are drawn again when the song changes, not on every update from the PC.
     */
    val nowTrack: StateFlow<com.htpcplayer.remote.data.NowTrack?> = _player
        .map { it.track }
        .distinctUntilChanged()
        .stateIn(viewModelScope, SharingStarted.Eagerly, null)

    /** The song playing's file (the lists' mark). */
    val playingUrl: StateFlow<String?> = _player
        .map { it.track?.url }
        .distinctUntilChanged()
        .stateIn(viewModelScope, SharingStarted.Eagerly, null)

    private val _toasts = MutableSharedFlow<String>(extraBufferCapacity = 8)
    val toasts: SharedFlow<String> = _toasts.asSharedFlow()

    private var eventsJob: Job? = null
    private var foreground = true

    // ---- the library
    private val _library = MutableStateFlow<LibraryIndex?>(null)
    val library: StateFlow<LibraryIndex?> = _library.asStateFlow()
    /** While the songs are read: how many of how many (null: not reading). */
    private val _libraryProgress = MutableStateFlow<Pair<Int, Int>?>(null)
    val libraryProgress: StateFlow<Pair<Int, Int>?> = _libraryProgress.asStateFlow()
    private var libraryJob: Job? = null
    private var libraryRev = -1
    private var librarySession = ""
    private var lyricSearchAvailable = true

    // the library page's place (kept while other pages open, like the mini player's)
    var category by mutableStateOf("modern")
    var tab by mutableIntStateOf(1)
    var query by mutableStateOf("")
    var lyricMode by mutableStateOf(false)
    private val _lyricResults = MutableStateFlow<List<Pair<Track, String>>?>(null)
    val lyricResults: StateFlow<List<Pair<Track, String>>?> = _lyricResults.asStateFlow()
    private val _lyricSearching = MutableStateFlow(false)
    val lyricSearching: StateFlow<Boolean> = _lyricSearching.asStateFlow()
    private var lyricSearchJob: Job? = null

    // ---- lyrics, queue, playlists
    private val _lyrics = MutableStateFlow<LyricsDoc?>(null)
    val lyrics: StateFlow<LyricsDoc?> = _lyrics.asStateFlow()
    private var lyricsUrl = ""
    private val _queue = MutableStateFlow<QueuePage?>(null)
    val queue: StateFlow<QueuePage?> = _queue.asStateFlow()
    private val _playlists = MutableStateFlow<List<Playlist>?>(null)
    val playlists: StateFlow<List<Playlist>?> = _playlists.asStateFlow()
    private val _playlistTracks = MutableStateFlow<Map<String, List<Track>>>(emptyMap())
    val playlistTracks: StateFlow<Map<String, List<Track>>> = _playlistTracks.asStateFlow()

    // ---- the look: the PC's theme, the cover's colors, the next song
    private val _pcTheme = MutableStateFlow<com.htpcplayer.remote.data.PcTheme?>(null)
    val pcTheme: StateFlow<com.htpcplayer.remote.data.PcTheme?> = _pcTheme.asStateFlow()
    private val _albumColors = MutableStateFlow<AlbumColors?>(null)
    val albumColors: StateFlow<AlbumColors?> = _albumColors.asStateFlow()
    private val _upNext = MutableStateFlow<Track?>(null)
    val upNext: StateFlow<Track?> = _upNext.asStateFlow()
    /** The song before (its cover waits at the left of Now playing's, for the swipe). */
    private val _previous = MutableStateFlow<Track?>(null)
    val previous: StateFlow<Track?> = _previous.asStateFlow()
    private var colorsJob: Job? = null

    // ---- finding a PC
    private val _found = MutableStateFlow<List<FoundPc>>(emptyList())
    val found: StateFlow<List<FoundPc>> = _found.asStateFlow()
    private val _scanning = MutableStateFlow(false)
    val scanning: StateFlow<Boolean> = _scanning.asStateFlow()
    private val _pairing = MutableStateFlow(false)
    val pairing: StateFlow<Boolean> = _pairing.asStateFlow()

    /** Done when the library kept on the phone is read (the PC's is compared with it). */
    private val cacheRead = kotlinx.coroutines.CompletableDeferred<Unit>()

    init {
        viewModelScope.launch {
            try {
                loadCache()
            } finally {
                cacheRead.complete(Unit)
            }
        }
        if (prefs.paired) connect()
    }

    private fun toast(text: String) {
        _toasts.tryEmit(text)
    }

    /** A line in the toast (from a page). */
    fun say(text: String) = toast(text)

    /** A text in the app's language (Settings › Language). */
    private fun str(id: Int, vararg args: Any): String = com.htpcplayer.remote.LocaleWrap.wrap(app).getString(id, *args)

    private fun errorText(e: Exception): String = when (e) {
        is ApiException -> when (e.error) {
            "player_not_connected" -> str(R.string.err_player_not_connected)
            "standalone_only" -> str(R.string.err_standalone_only)
            "timeout" -> str(R.string.err_timeout)
            else -> e.message ?: ""
        }
        else -> str(R.string.err_cant_reach)
    }

    // ================================================================ connection

    fun onForeground(on: Boolean) {
        foreground = on
        if (on && prefs.paired && eventsJob?.isActive != true) connect()
        if (!on) {
            // nothing to show: the live state stops until the app is opened again (downloads go on)
            eventsJob?.cancel()
            eventsJob = null
        }
    }

    fun connect() {
        eventsJob?.cancel()
        if (!prefs.paired) {
            _link.value = Link.Unpaired
            return
        }
        _link.value = Link.Connecting
        eventsJob = viewModelScope.launch {
            var wait = 1000L
            var first = true
            while (isActive) {
                try {
                    applyState(api.state())
                    _link.value = Link.Online
                    _linkError.value = ""
                    wait = 1000L
                    if (first) {
                        first = false
                        refreshLibrary(force = false)
                        refreshTheme()
                    }
                    api.listen { name, data ->
                        when (name) {
                            "state" -> runCatching { applyState(PlayerState.from(JSONObject(data), SystemClock.elapsedRealtime())) }
                            "library" -> refreshLibrary(force = true)
                            // lyrics found or downloaded on the PC for the song playing
                            "lyrics" -> reloadLyrics()
                        }
                    }
                } catch (e: CancellationException) {
                    throw e
                } catch (e: ApiException) {
                    if (e.code == 401) {
                        _link.value = Link.Unpaired
                        _linkError.value = str(R.string.connect_forgotten)
                        prefs.forgetPc()
                        return@launch
                    }
                    _link.value = Link.Offline
                    _linkError.value = e.message ?: ""
                } catch (e: Exception) {
                    _link.value = Link.Offline
                    _linkError.value = str(R.string.err_cant_reach)
                }
                delay(wait)
                wait = (wait * 2).coerceAtMost(10_000L)
            }
        }
    }

    private fun applyState(s: PlayerState) {
        val before = _player.value
        _player.value = s
        val url = s.track?.url ?: ""
        if (url != lyricsUrl) {
            lyricsUrl = url
            _lyrics.value = null
            if (url.isNotEmpty()) loadLyrics(url)
            if (before.track?.url != url && stack.lastOrNull() == Page.Queue) loadQueue()
            onTrackChanged(url)
        }
    }

    /** A new song: its cover's colors, the next song, and the PC's colors (they can follow the album). */
    private fun onTrackChanged(url: String) {
        colorsJob?.cancel()
        colorsJob = viewModelScope.launch {
            if (url.isEmpty()) {
                _albumColors.value = null
                _upNext.value = null
                return@launch
            }
            val cover = known(Track(url = url, title = "")).coverUrl
            _albumColors.value = AlbumColorReader.read(app, api.artUrl(cover, 260))
            if (_pcTheme.value?.accentFromAlbum == true) refreshTheme()
            loadUpNext()
        }
    }

    /** The PC's theme colors and the mini player's background (/api/phone/info). */
    fun refreshTheme() {
        viewModelScope.launch {
            try {
                _pcTheme.value = com.htpcplayer.remote.data.PcTheme.from(api.info().optJSONObject("theme")) ?: _pcTheme.value
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                // keeps the colors it has
            }
        }
    }

    private suspend fun loadUpNext() {
        try {
            val head = api.queue(0, 1)
            if (head.current < 0) {
                _upNext.value = null
                _previous.value = null
                return
            }
            _upNext.value = api.queue(head.current + 1, 1).tracks.firstOrNull()?.let { known(it) }
            _previous.value = if (head.current > 0) api.queue(head.current - 1, 1).tracks.firstOrNull()?.let { known(it) } else null
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            _upNext.value = null
        }
    }

    // ================================================================ pairing

    fun scan() {
        if (_scanning.value) return
        viewModelScope.launch {
            _scanning.value = true
            try {
                _found.value = Discovery.scan(app)
            } finally {
                _scanning.value = false
            }
        }
    }

    /** The code shown on the PC: on success the phone keeps its key and connects. */
    fun pair(host: String, port: Int, code: String, onError: (String) -> Unit) {
        if (_pairing.value) return
        viewModelScope.launch {
            _pairing.value = true
            try {
                val name = Build.MODEL?.takeIf { it.isNotBlank() } ?: str(R.string.connect_this_phone)
                val o = api.pair(host.trim(), port, code.filter { it.isDigit() }, name)
                val token = o.optString("token")
                if (token.isEmpty()) throw ApiException(500, "no_token")
                prefs.pair(host.trim(), port, token, o.optString("name").ifEmpty { host })
                _linkError.value = ""
                connect()
            } catch (e: CancellationException) {
                throw e
            } catch (e: ApiException) {
                onError(
                    when (e.error) {
                        "wrong_code" -> str(R.string.connect_wrong_code)
                        "no_pairing_code" -> str(R.string.connect_no_code)
                        else -> e.message ?: ""
                    }
                )
            } catch (e: Exception) {
                onError(str(R.string.err_cant_reach))
            } finally {
                _pairing.value = false
            }
        }
    }

    fun unpair() {
        com.htpcplayer.remote.media.MediaService.stop(app)
        eventsJob?.cancel()
        eventsJob = null
        prefs.forgetPc()
        _link.value = Link.Unpaired
        _player.value = PlayerState()
        home()
    }

    // ================================================================ the player's controls

    /** A control, with the state it answers shown at once. */
    fun command(path: String, vararg params: Pair<String, Any?>) {
        viewModelScope.launch {
            try {
                applyState(api.command(path, params.toMap()))
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    fun playPause() {
        val s = _player.value
        // shown at once; the PC's answer follows
        _player.value = s.copy(
            state = if (s.playing) "paused" else "playing",
            positionMs = s.positionAt(SystemClock.elapsedRealtime()),
            receivedAt = SystemClock.elapsedRealtime(),
        )
        command("/api/playpause")
    }

    fun seek(ms: Long) {
        val s = _player.value
        _player.value = s.copy(positionMs = ms, receivedAt = SystemClock.elapsedRealtime())
        command("/api/seek", "position" to ms)
    }

    fun setVolume(v: Int) {
        _player.value = _player.value.copy(volume = v)
        command("/api/volume", "value" to v)
    }

    fun toggleFavorite() {
        val t = _player.value.track ?: return
        command("/api/favorite", "value" to !t.favorite)
    }

    fun rate(stars: Double) {
        command("/api/rating", "value" to stars)
    }

    fun favoriteTrack(t: Track, value: Boolean) {
        viewModelScope.launch {
            try {
                api.favorite(t.url, value)
                toast(str(if (value) R.string.toast_favorited else R.string.toast_unfavorited))
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    // ================================================================ the PC's videos (PC 2.18)

    private val _videos = MutableStateFlow<List<com.htpcplayer.remote.data.VideoEntry>?>(null)
    val videos: StateFlow<List<com.htpcplayer.remote.data.VideoEntry>?> = _videos
    private val _videosLoading = MutableStateFlow(false)
    val videosLoading: StateFlow<Boolean> = _videosLoading
    private val _videosError = MutableStateFlow("")
    val videosError: StateFlow<String> = _videosError
    /** The Videos page's tab (music, live, dvd, movies, shows, other). */
    var videoTab by mutableStateOf("")

    fun loadVideos() {
        if (_videosLoading.value) return
        _videosLoading.value = true
        viewModelScope.launch {
            try {
                _videos.value = api.videos().first
                _videosError.value = ""
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                _videosError.value = if (e is ApiException && e.error == "unknown_endpoint") str(R.string.videos_needs_pc) else errorText(e)
            } finally {
                _videosLoading.value = false
            }
        }
    }

    /** Plays a video on the PC (resume: from where it was left), then shows Now playing. */
    fun playVideo(id: String, resume: Boolean = true) {
        viewModelScope.launch {
            try {
                api.playVideo(id, resume)
                toast(str(R.string.toast_playing))
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(if (e is ApiException && e.error == "unknown_endpoint") str(R.string.videos_needs_pc) else errorText(e))
            }
        }
    }

    // ================================================================ videos watched on the phone (the media server, PC 2.38)

    private val _streamServer = MutableStateFlow<com.htpcplayer.remote.data.StreamServer?>(null)
    /** The PC's media server, when it's on (videos can be watched on the phone). */
    val streamServer: StateFlow<com.htpcplayer.remote.data.StreamServer?> = _streamServer
    private val _phoneVideos = MutableStateFlow<List<com.htpcplayer.remote.data.StreamVideo>?>(null)
    val phoneVideos: StateFlow<List<com.htpcplayer.remote.data.StreamVideo>?> = _phoneVideos
    private val _phoneVideosLoading = MutableStateFlow(false)
    val phoneVideosLoading: StateFlow<Boolean> = _phoneVideosLoading
    private val _phoneVideosError = MutableStateFlow("")
    val phoneVideosError: StateFlow<String> = _phoneVideosError
    /** The page's tab (movies, shows, music, other). */
    var phoneVideoTab by mutableStateOf("")

    /** Asks the PC for its media server again (a fresh sign-in); null when it's off. */
    private suspend fun freshStreamServer(): com.htpcplayer.remote.data.StreamServer? {
        val server = try {
            api.streamServer()
        } catch (e: ApiException) {
            if (e.error == "unknown_endpoint") null else throw e
        }
        _streamServer.value = server
        return server
    }

    fun loadPhoneVideos() {
        if (_phoneVideosLoading.value) return
        _phoneVideosLoading.value = true
        viewModelScope.launch {
            try {
                val server = freshStreamServer()
                if (server == null) {
                    _phoneVideos.value = null
                    _phoneVideosError.value = str(R.string.watch_no_server)
                    return@launch
                }
                val all = ArrayList<com.htpcplayer.remote.data.StreamVideo>()
                // (Lyra's own videos only — music videos, lives and DVDs: Atlas' films and shows aren't listed here)
                if (server.musicVideos) all += api.streamVideos(server, "music")
                _phoneVideos.value = all.filter { it.playable }
                _phoneVideosError.value = ""
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                _phoneVideosError.value = if (e is ApiException && e.error == "server_sign_in") str(R.string.watch_sign_in) else str(R.string.watch_cant_reach)
            } finally {
                _phoneVideosLoading.value = false
            }
        }
    }

    /** Plays one of the media server's videos on the phone (its own player, full screen). */
    fun watchOnPhone(context: android.content.Context, id: String, title: String) {
        viewModelScope.launch {
            try {
                val server = freshStreamServer()
                if (server == null) toast(str(R.string.watch_no_server))
                else com.htpcplayer.remote.ui.VideoPlayerActivity.start(context, server, id, title)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    /** The video the PC is playing, played on the phone too, in step with it (both play: the phone follows the PC). */
    fun watchInStep(context: android.content.Context) {
        val s = player.value
        val track = s.track
        if (!s.isVideo || track == null) return
        if (s.streamId.isEmpty()) {
            toast(str(R.string.watch_mirror_old_pc))
            return
        }
        viewModelScope.launch {
            try {
                val server = freshStreamServer()
                if (server == null) toast(str(R.string.watch_no_server))
                else com.htpcplayer.remote.ui.VideoPlayerActivity.start(
                    context, server, s.streamId, track.title, mirror = true, startMs = player.value.positionAt(SystemClock.elapsedRealtime())
                )
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    // ================================================================ playing songs

    fun play(tracks: List<Track>, start: Int = 0) = playUrls(tracks.map { it.url }, start)

    private fun playUrls(urls: List<String>, start: Int) {
        if (urls.isEmpty()) return
        viewModelScope.launch {
            try {
                api.play(urls, start.coerceIn(0, urls.size - 1))
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    /** mode: now, next, last or shuffle. */
    fun enqueue(tracks: List<Track>, mode: String) {
        if (tracks.isEmpty()) return
        viewModelScope.launch {
            try {
                api.queueAdd(tracks.map { it.url }, mode)
                toast(
                    when (mode) {
                        "next" -> str(R.string.toast_play_next)
                        "last" -> str(R.string.toast_added)
                        else -> str(R.string.toast_playing)
                    }
                )
                if (stack.lastOrNull() == Page.Queue) loadQueue()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    /** Saves these songs on the phone (Downloads page and a notification show how far). */
    fun download(title: String, tracks: List<Track>, playlistName: String? = null): Boolean {
        if (prefs.downloadTree.isEmpty()) {
            toast(str(R.string.dl_choose_folder_first))
            go(Page.Downloads)
            return false
        }
        Downloads.add(app, title, tracks.map { it.url }, playlistName)
        toast(str(R.string.toast_downloading, title))
        return true
    }

    // ================================================================ the library

    private fun cacheFile(): File = File(app.filesDir, "library-" + prefs.host.replace(Regex("[^A-Za-z0-9.]"), "_") + ".json")

    private suspend fun loadCache() {
        if (!prefs.paired) return
        val index = withContext(Dispatchers.IO) {
            runCatching {
                val f = cacheFile()
                if (!f.exists()) return@runCatching null
                val o = JSONObject(f.readText())
                libraryRev = o.optInt("rev", -1)
                librarySession = o.optString("session")
                LibraryIndex(Track.list(o.optJSONArray("tracks"))).prepare()
            }.getOrNull()
        }
        if (index != null && _library.value == null) _library.value = index
    }

    private suspend fun saveCache(tracks: List<Track>, rev: Int, session: String) = withContext(Dispatchers.IO) {
        runCatching {
            val a = JSONArray()
            for (t in tracks) a.put(t.toJson())
            val f = cacheFile()
            val tmp = File(f.path + ".tmp")
            tmp.writeText(JSONObject().put("rev", rev).put("session", session).put("tracks", a).toString())
            tmp.renameTo(f)
        }
    }

    /** Reads the PC's songs again (all of them, in pages). force: even when the library's version is the same. */
    fun refreshLibrary(force: Boolean) {
        if (libraryJob?.isActive == true) return
        libraryJob = viewModelScope.launch {
            try {
                cacheRead.await()
                val info = api.info()
                lyricSearchAvailable = info.optBoolean("lyricSearch", true)
                canEditLyrics = info.optBoolean("lyricsEdit", false)
                _streamServer.value = com.htpcplayer.remote.data.StreamServer.from(info.optJSONObject("streamServer"), prefs.host)
                val rev = info.optInt("rev", 0)
                val session = info.optString("session")
                // the same library as the one kept on the phone: nothing to read
                if (!force && rev == libraryRev && session == librarySession && session.isNotEmpty() && _library.value != null) return@launch
                val all = ArrayList<Track>()
                var offset = 0
                var total = Int.MAX_VALUE
                while (offset < total) {
                    // read and parsed off the screen's thread (the answer comes compressed from PC 2.0.32 on)
                    val page = withContext(Dispatchers.Default) {
                        val o = api.tracksPage(offset, 10000)
                        if (o.optBoolean("loading")) Triple(true, o.optInt("loaded") to o.optInt("total"), emptyList<Track>())
                        else Triple(false, o.optInt("total") to o.optInt("total"), Track.list(o.optJSONArray("tracks")))
                    }
                    if (page.first) {
                        _libraryProgress.value = page.second
                        delay(1500)
                        continue
                    }
                    total = page.second.second
                    if (page.third.isEmpty()) break
                    all.addAll(page.third)
                    offset += page.third.size
                    _libraryProgress.value = offset to total
                }
                val index = withContext(Dispatchers.Default) { LibraryIndex(all).prepare() }
                _library.value = index
                libraryRev = rev
                librarySession = session
                if (category !in index.categories) category = "modern"
                saveCache(all, rev, session)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (_library.value == null) toast(errorText(e))
            } finally {
                _libraryProgress.value = null
            }
        }
    }

    val canSearchLyrics: Boolean get() = lyricSearchAvailable

    fun searchLyrics(q: String) {
        lyricSearchJob?.cancel()
        val text = q.trim()
        if (text.isEmpty()) {
            _lyricResults.value = null
            return
        }
        lyricSearchJob = viewModelScope.launch {
            delay(450)   // while typing
            _lyricSearching.value = true
            try {
                val hits = api.lyricSearch(text)
                val byUrl = _library.value?.byUrl ?: emptyMap()
                _lyricResults.value = hits.mapNotNull { (url, line) -> byUrl[url]?.let { it to line } }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
                _lyricResults.value = emptyList()
            } finally {
                _lyricSearching.value = false
            }
        }
    }

    // ================================================================ lyrics, queue, playlists

    private fun loadLyrics(url: String, retry: Int = 0) {
        viewModelScope.launch {
            try {
                val doc = api.lyrics(url)
                if (lyricsUrl == url) _lyrics.value = doc
                // none yet: the PC may still be finding them (asked again after 5, 15 and 40 s)
                if (!doc.found && retry < 3 && lyricsUrl == url) {
                    delay(longArrayOf(5_000, 15_000, 40_000)[retry])
                    if (lyricsUrl == url) loadLyrics(url, retry + 1)
                }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (lyricsUrl == url) _lyrics.value = LyricsDoc(url, false, false, "", emptyList())
            }
        }
    }

    /** The PC can save lyrics edited here (an older PC can't). */
    var canEditLyrics: Boolean = false
        private set

    /** The playing song's lyrics, edited here, saved on the PC; they're read again after. */
    fun saveLyrics(text: String, done: (Boolean) -> Unit) {
        val url = _player.value.track?.url ?: return done(false)
        viewModelScope.launch {
            try {
                api.saveLyrics(url, text)
                toast(str(R.string.lyrics_saved))
                done(true)
                delay(900)
                if (lyricsUrl == url) loadLyrics(url)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
                done(false)
            }
        }
    }

    fun reloadLyrics() {
        val url = _player.value.track?.url ?: return
        loadLyrics(url)
    }

    fun loadQueue() {
        viewModelScope.launch {
            try {
                // from a little before the playing song
                val first = api.queue(0, 500)
                _queue.value = first
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    fun jumpTo(index: Int) {
        viewModelScope.launch {
            try {
                api.queueJump(index)
                delay(500)
                loadQueue()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    /** Drag and drop in the queue: the song at "from" goes to "to" (places counted from the queue's start). */
    fun moveInQueue(from: Int, to: Int) {
        if (from == to) return
        viewModelScope.launch {
            try {
                api.queueMove(from, to)
                delay(350)
                loadQueue()
                loadUpNext()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
                loadQueue()
            }
        }
    }

    fun removeFromQueue(index: Int) {
        viewModelScope.launch {
            try {
                api.queueRemove(index)
                delay(300)
                loadQueue()
                loadUpNext()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    /** Clears the queue on the PC: the songs after the one playing, or all of it. */
    fun clearQueue(upcoming: Boolean) {
        viewModelScope.launch {
            try {
                api.queueClear(upcoming)
                delay(300)
                loadQueue()
                loadUpNext()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    fun loadPlaylists() {
        viewModelScope.launch {
            try {
                _playlists.value = api.playlists()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
                if (_playlists.value == null) _playlists.value = emptyList()
            }
        }
    }

    fun loadPlaylist(url: String) {
        viewModelScope.launch {
            try {
                val tracks = api.playlist(url)
                _playlistTracks.value = _playlistTracks.value + (url to tracks)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(errorText(e))
            }
        }
    }

    /** The library's song for a url (with its category and cover), else the song as it came. */
    fun known(t: Track): Track = _library.value?.byUrl?.get(t.url) ?: t

    fun coverSize(big: Boolean = false): Int = when {
        big -> if (prefs.largeCovers) 1200 else 700
        prefs.largeCovers -> 500
        else -> 260
    }

    fun artUrl(trackUrl: String, big: Boolean = false): String = api.artUrl(trackUrl, coverSize(big))
}

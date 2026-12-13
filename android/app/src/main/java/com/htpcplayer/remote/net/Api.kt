package com.htpcplayer.remote.net

import android.os.SystemClock
import com.htpcplayer.remote.data.LyricsDoc
import com.htpcplayer.remote.data.ManifestFile
import com.htpcplayer.remote.data.PlayerState
import com.htpcplayer.remote.data.Playlist
import com.htpcplayer.remote.data.Prefs
import com.htpcplayer.remote.data.QueuePage
import com.htpcplayer.remote.data.Track
import com.htpcplayer.remote.data.VideoEntry
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.isActive
import kotlinx.coroutines.withContext
import okhttp3.Call
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONObject
import java.util.concurrent.TimeUnit

/** An answer from the PC that isn't OK: its HTTP status and the API's error ("not_paired", "wrong_code"…). */
class ApiException(val code: Int, val error: String) : Exception(if (error.isNotEmpty()) "$code $error" else "HTTP $code")

/**
 * The PC's API (docs/control-api.md › Phone remote): the player's controls, the library, lyrics, the queue, the playlists,
 * and the files to download. Every call but hello and pair sends the phone's key.
 */
class Api(private val prefs: Prefs) {
    private val http: OkHttpClient = OkHttpClient.Builder()
        .connectTimeout(5, TimeUnit.SECONDS)
        .readTimeout(40, TimeUnit.SECONDS)
        .build()

    /** For the live events: the PC sends the state every second, so 20 s of silence means it's gone. */
    private val events: OkHttpClient = http.newBuilder().readTimeout(20, TimeUnit.SECONDS).build()

    /** For downloads: big files, slow Wi-Fi. */
    val files: OkHttpClient = http.newBuilder().readTimeout(60, TimeUnit.SECONDS).build()

    private val jsonType = "application/json; charset=utf-8".toMediaType()

    fun base(host: String = prefs.host, port: Int = prefs.port): String = "http://$host:$port"

    private fun url(path: String, params: Map<String, Any?> = emptyMap(), host: String = prefs.host, port: Int = prefs.port): HttpUrl {
        val b = (base(host, port) + path).toHttpUrl().newBuilder()
        for ((k, v) in params) if (v != null) b.addQueryParameter(k, v.toString())
        return b.build()
    }

    private fun request(u: HttpUrl): Request.Builder =
        Request.Builder().url(u).apply { if (prefs.token.isNotEmpty()) header("X-Api-Token", prefs.token) }

    private fun exec(req: Request): JSONObject = http.newCall(req).execute().use { r ->
        val text = r.body?.string() ?: ""
        if (!r.isSuccessful) {
            val error = runCatching { JSONObject(text).optString("error") }.getOrDefault("")
            throw ApiException(r.code, error)
        }
        if (text.isBlank()) JSONObject() else JSONObject(text)
    }

    suspend fun get(path: String, params: Map<String, Any?> = emptyMap()): JSONObject = withContext(Dispatchers.IO) {
        exec(request(url(path, params)).get().build())
    }

    suspend fun post(path: String, body: JSONObject = JSONObject(), params: Map<String, Any?> = emptyMap()): JSONObject = withContext(Dispatchers.IO) {
        exec(request(url(path, params)).post(body.toString().toRequestBody(jsonType)).build())
    }

    // ---- finding and pairing

    suspend fun hello(host: String, port: Int): JSONObject = withContext(Dispatchers.IO) {
        exec(Request.Builder().url(url("/api/hello", host = host, port = port)).get().build())
    }

    /** The code shown on the PC → this phone's key. */
    suspend fun pair(host: String, port: Int, code: String, name: String): JSONObject = withContext(Dispatchers.IO) {
        val body = JSONObject().put("code", code).put("name", name)
        exec(Request.Builder().url(url("/api/pair", host = host, port = port)).post(body.toString().toRequestBody(jsonType)).build())
    }

    // ---- the player

    suspend fun state(): PlayerState = PlayerState.from(get("/api/state"), SystemClock.elapsedRealtime())

    /** A control (/api/play, /api/seek…): the answer is the new state. */
    suspend fun command(path: String, params: Map<String, Any?> = emptyMap()): PlayerState {
        val body = JSONObject()
        for ((k, v) in params) if (v != null) body.put(k, v)
        return PlayerState.from(post(path, body), SystemClock.elapsedRealtime())
    }

    /**
     * Reads /api/events until it ends (or this coroutine is cancelled): each event's name and data.
     * Throws when it can't connect or the line drops.
     */
    suspend fun listen(onEvent: (String, String) -> Unit) = withContext(Dispatchers.IO) {
        val call = events.newCall(request(url("/api/events")).get().header("Accept", "text/event-stream").build())
        val handle = coroutineContext[Job]?.invokeOnCompletion { call.cancel() }
        try {
            call.execute().use { r ->
                if (!r.isSuccessful) throw ApiException(r.code, "")
                val source = r.body?.source() ?: throw ApiException(r.code, "no_body")
                var name = "message"
                val data = StringBuilder()
                while (isActive) {
                    val line = source.readUtf8Line() ?: break
                    when {
                        line.isEmpty() -> {
                            if (data.isNotEmpty()) onEvent(name, data.toString())
                            name = "message"
                            data.setLength(0)
                        }
                        line.startsWith("event:") -> name = line.substring(6).trim()
                        line.startsWith("data:") -> data.append(line.substring(5).trim())
                    }
                }
            }
        } finally {
            handle?.dispose()
        }
    }

    // ---- the library

    suspend fun info(): JSONObject = get("/api/phone/info")

    suspend fun tracksPage(offset: Int, limit: Int): JSONObject = get("/api/phone/tracks", mapOf("offset" to offset, "limit" to limit))

    /** A song's cover, made small on the PC (the key goes in the address, for the image loader). */
    fun artUrl(trackUrl: String, size: Int): String =
        if (trackUrl.startsWith("video:")) videoArtUrl(trackUrl.removePrefix("video:"), size)
        else url("/api/phone/art", mapOf("size" to size, "url" to trackUrl, "token" to prefs.token)).toString()

    /** A video's poster (a video playing on the PC: its Now Playing picture, colors and background) (PC 2.17). */
    fun videoArtUrl(id: String, size: Int, fanart: Boolean = false): String =
        url("/api/phone/video-art", mapOf("size" to size, "id" to id, "kind" to if (fanart) "fanart" else "poster", "token" to prefs.token)).toString()

    /** The PC's video library (PC 2.18): the videos, and the one playing (its id, or null). */
    suspend fun videos(): Pair<List<VideoEntry>, String?> {
        val o = get("/api/phone/videos")
        return VideoEntry.list(o.optJSONArray("videos")) to (if (o.isNull("playing")) null else o.optString("playing").ifBlank { null })
    }

    /** Plays a video on the PC (resume: from where it was left). */
    /** The PC's media server, for watching on the phone: null when it isn't on (PC 2.38). */
    suspend fun streamServer(): com.htpcplayer.remote.data.StreamServer? =
        com.htpcplayer.remote.data.StreamServer.from(get("/api/phone/stream-server").optJSONObject("server"), prefs.host)

    /** The media server's videos (one library: "music" or "atlas"). */
    suspend fun streamVideos(server: com.htpcplayer.remote.data.StreamServer, library: String): List<com.htpcplayer.remote.data.StreamVideo> =
        withContext(Dispatchers.IO) {
            val req = Request.Builder().url(server.url("/lyra/v1/videos", "library=$library&count=5000")).get().build()
            http.newCall(req).execute().use { r ->
                if (!r.isSuccessful) throw ApiException(r.code, if (r.code == 401) "server_sign_in" else "")
                com.htpcplayer.remote.data.StreamVideo.list(JSONObject(r.body?.string() ?: "{}").optJSONArray("videos"))
            }
        }

    suspend fun playVideo(id: String, resume: Boolean) {
        post("/api/phone/play-video", params = mapOf("id" to id, "resume" to if (resume) 1 else 0))
    }

    /** A soundtrack's picture (the game's, show's or franchise's), kept beside its songs on the PC (2.0.34). */
    fun backdropUrl(trackUrl: String, size: Int): String =
        url("/api/phone/backdrop", mapOf("size" to size, "url" to trackUrl, "token" to prefs.token)).toString()

    /** A franchise's own picture (beside its songs on the PC), for its small square in the lists; 404 when it has none. */
    fun franchiseIconUrl(trackUrl: String, size: Int): String =
        url("/api/phone/backdrop", mapOf("size" to size, "url" to trackUrl, "icon" to 1, "token" to prefs.token)).toString()

    fun artistArtUrl(name: String, size: Int): String =
        url("/api/phone/artist-art", mapOf("size" to size, "name" to name, "token" to prefs.token)).toString()

    /** The playing video's or song's picture from /api/state's "cover" ("/api/cover?v=…"). */
    fun stateCoverUrl(path: String): String {
        val sep = if (path.contains('?')) "&" else "?"
        return base() + path + sep + "token=" + java.net.URLEncoder.encode(prefs.token, "UTF-8")
    }

    suspend fun lyrics(url: String?): LyricsDoc = LyricsDoc.from(get("/api/phone/lyrics", mapOf("url" to url)))

    /** Lyrics edited on the phone, saved on the PC (as its "Save as" setting says: .lrc, the song file, or both). */
    suspend fun saveLyrics(url: String, text: String) {
        post("/api/phone/lyrics-save", JSONObject().put("url", url).put("text", text))
    }

    /** Search lyrics: each song's url and the line with the words. */
    suspend fun lyricSearch(query: String): List<Pair<String, String>> {
        val items = get("/api/phone/lyric-search", mapOf("q" to query)).optJSONArray("items") ?: JSONArray()
        return (0 until items.length()).mapNotNull { i ->
            items.optJSONObject(i)?.let { it.optString("url") to it.optString("line") }
        }.filter { it.first.isNotEmpty() }
    }

    // ---- playing songs

    suspend fun play(urls: List<String>, start: Int) {
        post("/api/phone/play", JSONObject().put("urls", JSONArray(urls)).put("start", start))
    }

    /** mode: now, next, last or shuffle. */
    suspend fun queueAdd(urls: List<String>, mode: String) {
        post("/api/phone/queue-add", JSONObject().put("urls", JSONArray(urls)).put("mode", mode))
    }

    suspend fun queue(offset: Int, limit: Int): QueuePage {
        val o = get("/api/phone/queue", mapOf("offset" to offset, "limit" to limit))
        return QueuePage(o.optInt("offset"), o.optInt("current", -1), o.optBoolean("hasMore"), Track.list(o.optJSONArray("tracks")))
    }

    suspend fun queueJump(index: Int) {
        post("/api/phone/queue-jump", params = mapOf("index" to index))
    }

    /** Moves the queue's song at "from" to "to" (both counted from the start of the queue). */
    suspend fun queueMove(from: Int, to: Int) {
        post("/api/phone/queue-move", params = mapOf("from" to from, "to" to to))
    }

    /** upcoming: only the songs after the one playing; else the whole queue. */
    suspend fun queueClear(upcoming: Boolean) {
        post("/api/phone/queue-clear", params = mapOf("upcoming" to upcoming))
    }

    suspend fun queueRemove(index: Int) {
        post("/api/phone/queue-remove", params = mapOf("index" to index))
    }

    suspend fun playlists(): List<Playlist> {
        val a = get("/api/phone/playlists").optJSONArray("playlists") ?: JSONArray()
        return (0 until a.length()).mapNotNull { i -> a.optJSONObject(i)?.let { Playlist(it.optString("url"), it.optString("name")) } }
            .filter { it.url.isNotEmpty() }
    }

    suspend fun playlist(url: String): List<Track> = Track.list(get("/api/phone/playlist", mapOf("url" to url)).optJSONArray("tracks"))

    suspend fun favorite(url: String, value: Boolean) {
        post("/api/phone/favorite", JSONObject().put("url", url).put("value", value))
    }

    suspend fun rating(url: String, stars: Double) {
        post("/api/phone/rating", JSONObject().put("url", url).put("value", stars))
    }

    // ---- downloads

    suspend fun manifest(urls: List<String>, extras: Boolean): List<ManifestFile> {
        val o = post("/api/phone/manifest", JSONObject().put("urls", JSONArray(urls)).put("extras", extras))
        val a = o.optJSONArray("files") ?: JSONArray()
        return (0 until a.length()).mapNotNull { i ->
            a.optJSONObject(i)?.let {
                ManifestFile(
                    it.optString("path"), it.optString("rel"), it.optLong("size"), it.optLong("mtime"), it.optString("kind"),
                    base = if (it.isNull("base")) "" else it.optString("base"),
                    category = if (it.isNull("category")) "" else it.optString("category"),
                )
            }
        }.filter { it.path.isNotEmpty() && it.rel.isNotEmpty() }
    }

    /** One file, from this byte on (0: all of it). The caller reads and closes the answer. */
    fun fileCall(path: String, from: Long): Call {
        val b = request(url("/api/phone/file", mapOf("path" to path))).get()
        if (from > 0) b.header("Range", "bytes=$from-")
        return files.newCall(b.build())
    }
}

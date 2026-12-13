package com.htpcplayer.remote.data

import org.json.JSONArray
import org.json.JSONObject
import java.security.MessageDigest

/**
 * The PC's media server (its plugin), for watching videos on the phone: its port and a sign-in for it (the user and a
 * salted token, as Subsonic apps sign in — never the password), from the PC's /api/phone/info. Reached at the address
 * the PC is reached at (at home, or away through Tailscale).
 */
data class StreamServer(
    val host: String,
    val port: Int,
    val user: String,
    val token: String,
    val salt: String,
    val name: String,
    val musicVideos: Boolean,
    val atlas: Boolean,
) {
    val base: String get() = "http://$host:$port"

    /** The sign-in, as query parameters. */
    val auth: String get() = "u=" + java.net.URLEncoder.encode(user, "UTF-8") + "&t=$token&s=$salt&c=LyraRemote"

    fun url(path: String, params: String = ""): String = "$base$path?$auth" + if (params.isNotEmpty()) "&$params" else ""

    fun poster(id: String, size: Int = 300): String = url("/lyra/v1/videos/$id/poster", "size=$size")
    fun fanart(id: String, size: Int = 1280): String = url("/lyra/v1/videos/$id/fanart", "size=$size")

    companion object {
        fun from(o: JSONObject?, host: String): StreamServer? {
            if (o == null || host.isEmpty()) return null
            val port = o.optInt("port", 0)
            if (port <= 0 || o.optString("user").isEmpty()) return null
            return StreamServer(
                host, port, o.optString("user"), o.optString("token"), o.optString("salt"), o.optString("name", "Lyra"),
                o.optBoolean("musicVideos", true), o.optBoolean("atlas", true),
            )
        }

        /** The media server's id for a video of Lyra's own library (the PC's Videos page): "vi-" + SHA-1 of "music:<id>". */
        fun lyraVideoId(pcId: String): String {
            val hash = MessageDigest.getInstance("SHA-1").digest(("music:$pcId").lowercase().toByteArray(Charsets.UTF_8))
            return "vi-" + hash.joinToString("") { "%02x".format(it) }.substring(0, 16)
        }
    }
}

/** A video the media server has: Lyra's music videos and concerts, Atlas' films, shows and anime. */
data class StreamVideo(
    val id: String,
    val library: String,
    val kind: String,
    val title: String,
    val artist: String?,
    val show: String?,
    val season: Int?,
    val episode: Int?,
    val episodeTitle: String?,
    val year: Int?,
    val runtimeMin: Int?,
    val hasPoster: Boolean,
    val playable: Boolean,
    val watched: Boolean,
) {
    /** The tab it's in on the phone's page. */
    val tab: String
        get() = when {
            !show.isNullOrEmpty() -> "shows"
            kind == "Movie" -> "movies"
            library == "music" || kind in setOf("MusicVideo", "Live", "MusicDvd") -> "music"
            else -> "other"
        }

    /** What it's grouped under: the show, the artist (music), or nothing. */
    val group: String
        get() = when (tab) {
            "shows" -> show.orEmpty()
            "music" -> artist.orEmpty()
            else -> ""
        }

    /** Its line's title: an episode's number and name, or the title. */
    val label: String
        get() = if (tab == "shows") {
            val number = listOfNotNull(season?.let { "S%02d".format(it) }, episode?.let { "E%02d".format(it) }).joinToString("")
            listOf(number, episodeTitle ?: title).filter { it.isNotEmpty() }.joinToString(" · ")
        } else title

    companion object {
        private fun JSONObject.str(name: String): String? = if (isNull(name)) null else optString(name).ifEmpty { null }
        private fun JSONObject.int(name: String): Int? = if (isNull(name) || !has(name)) null else optInt(name)

        fun list(a: JSONArray?): List<StreamVideo> {
            if (a == null) return emptyList()
            return (0 until a.length()).mapNotNull { i ->
                val o = a.optJSONObject(i) ?: return@mapNotNull null
                StreamVideo(
                    o.optString("id"), o.optString("library"), o.optString("kind"), o.optString("title"), o.str("artist"),
                    o.str("show"), o.int("season"), o.int("episode"), o.str("episodeTitle"), o.int("year"), o.int("runtimeMin"),
                    o.optBoolean("hasPoster"), o.optBoolean("playable", true), o.optBoolean("watched"),
                )
            }
        }
    }
}

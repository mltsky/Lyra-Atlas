package com.htpcplayer.remote.data

import org.json.JSONArray
import org.json.JSONObject

/** A song of the PC's library, as /api/phone/tracks sends it (only the fields it has). */
data class Track(
    val url: String,
    val title: String,
    val artist: String = "",
    val album: String = "",
    val albumArtist: String = "",
    val year: String = "",
    val genre: String = "",
    val track: Int = 0,
    val disc: Int = 0,
    val discs: Int = 0,
    val discName: String = "",
    val releaseType: String = "",
    val rating: Double = 0.0,
    val favorite: Boolean = false,
    val banned: Boolean = false,
    val length: String = "",
    val category: String = "modern",
    val composer: String = "",
    /** The composer's period (by their years, named by the PC), classical only. */
    val period: String = "",
    val conductor: String = "",
    val work: String = "",
    val movement: Int = 0,
    val movementName: String = "",
    /** A big work's part or act ("Part One", "Act II"), classical only (PC 2.38). */
    val section: String = "",
    /** The kind of work (symphony, opera, passion…: its genre, else its title) and what its levels are called. */
    val form: String = "",
    val sectionNoun: String = "",
    val itemNoun: String = "",
    val franchise: String = "",
    val soundtrackType: String = "",
    val soundtrackFor: String = "",
    val cover: String = "",
    /** A soundtrack marked "Not part of a franchise" on the PC: left out of Franchises. */
    val standalone: Boolean = false,
    /** The artists' names in Latin letters (from the PC), when written in another script. */
    val artistRoman: String = "",
    val albumArtistRoman: String = "",
) {
    /** The song whose cover stands for this one (the album's). */
    val coverUrl: String get() = cover.ifEmpty { url }

    /** The album's artist, else the song's. */
    val shownAlbumArtist: String get() = albumArtist.ifBlank { artist }

    /** The file's name on the PC ("01 Song.flac"). */
    val fileName: String get() = url.substringAfterLast('\\').substringAfterLast('/')

    fun toJson(): JSONObject = JSONObject().apply {
        put("url", url)
        put("title", title)
        fun s(key: String, value: String) { if (value.isNotEmpty()) put(key, value) }
        fun n(key: String, value: Int) { if (value > 0) put(key, value) }
        s("artist", artist); s("album", album); s("albumArtist", albumArtist); s("year", year); s("genre", genre)
        n("track", track); n("disc", disc); n("discs", discs); s("discName", discName); s("releaseType", releaseType)
        if (rating > 0) put("rating", rating)
        if (favorite) put("favorite", true)
        if (banned) put("banned", true)
        s("length", length); put("category", category); s("composer", composer); s("period", period); s("conductor", conductor)
        s("work", work); n("movement", movement); s("movementName", movementName); s("franchise", franchise)
        s("section", section); s("form", form); s("sectionNoun", sectionNoun); s("itemNoun", itemNoun)
        s("soundtrackType", soundtrackType); s("soundtrackFor", soundtrackFor); s("cover", cover)
        if (standalone) put("standalone", true)
        s("artistRoman", artistRoman); s("albumArtistRoman", albumArtistRoman)
    }

    companion object {
        fun from(o: JSONObject) = Track(
            url = o.optString("url"),
            title = o.optString("title").ifEmpty { o.optString("url").substringAfterLast('\\').substringAfterLast('/') },
            artist = o.optString("artist"),
            album = o.optString("album"),
            albumArtist = o.optString("albumArtist"),
            year = o.optString("year"),
            genre = o.optString("genre"),
            track = o.optInt("track"),
            disc = o.optInt("disc"),
            discs = o.optInt("discs"),
            discName = o.optString("discName"),
            releaseType = o.optString("releaseType"),
            rating = o.optDouble("rating", 0.0).let { if (it.isNaN()) 0.0 else it },
            favorite = o.optBoolean("favorite"),
            banned = o.optBoolean("banned"),
            length = o.optString("length"),
            category = o.optString("category").ifEmpty { "modern" },
            composer = o.optString("composer"),
            period = o.optString("period"),
            conductor = o.optString("conductor"),
            work = o.optString("work"),
            movement = o.optInt("movement"),
            movementName = o.optString("movementName"),
            section = o.optString("section"),
            form = o.optString("form"),
            sectionNoun = o.optString("sectionNoun"),
            itemNoun = o.optString("itemNoun"),
            franchise = o.optString("franchise"),
            soundtrackType = o.optString("soundtrackType"),
            artistRoman = o.optString("artistRoman"),
            albumArtistRoman = o.optString("albumArtistRoman"),
            soundtrackFor = o.optString("soundtrackFor"),
            cover = o.optString("cover"),
            standalone = o.optBoolean("standalone"),
        )

        fun list(a: JSONArray?): List<Track> {
            if (a == null) return emptyList()
            return (0 until a.length()).mapNotNull { a.optJSONObject(it)?.let(::from) }.filter { it.url.isNotEmpty() }
        }
    }
}

/** The song playing on the PC, from /api/state. */
data class NowTrack(
    val url: String,
    val title: String,
    val artist: String,
    val album: String,
    val albumArtist: String,
    val year: String,
    val rating: Double,
    val favorite: Boolean,
    val banned: Boolean,
)

/** What the PC's player is doing (/api/state, and the "state" events). */
data class PlayerState(
    val connected: Boolean = false,
    val engine: String = "",
    val source: String = "none",
    val state: String = "stopped",
    val positionMs: Long = 0,
    val durationMs: Long = 0,
    val volume: Int = 0,
    val muted: Boolean = false,
    val shuffle: Boolean = false,
    val repeat: String = "none",
    val track: NowTrack? = null,
    val cover: String? = null,
    /** The video playing on the PC, as the media server knows it (to watch it here, in step): "" for none (PC 2.38). */
    val streamId: String = "",
    /** When this arrived (elapsedRealtime), to move the position on between updates. */
    val receivedAt: Long = 0,
) {
    val playing: Boolean get() = state == "playing"

    /** A video plays on the PC (its title and artist or show stand in for the song's). */
    val isVideo: Boolean get() = source == "video"

    /** The position now, counting the time since this state came. */
    fun positionAt(now: Long): Long {
        if (!playing) return positionMs
        val p = positionMs + (now - receivedAt)
        return if (durationMs > 0) p.coerceAtMost(durationMs) else p
    }

    companion object {
        fun from(o: JSONObject, now: Long): PlayerState {
            val t = o.optJSONObject("track")
            // a video playing: shown as the song would be (title; artist or show; "Video" with its year or episode)
            val v = if (o.optString("source") == "video") o.optJSONObject("video") else null
            val videoTrack = v?.let {
                val show = it.optString("show").takeIf { s -> s.isNotBlank() && s != "null" }
                val artist = it.optString("artist").takeIf { s -> s.isNotBlank() && s != "null" }
                val season = it.optInt("season", 0)
                val episode = it.optInt("episode", 0)
                val year = it.optInt("year", 0)
                NowTrack(
                    // (the PC's video id: its poster comes from /api/phone/video-art; older PCs: the title)
                    url = "video:" + it.optString("id").ifBlank { it.optString("title") },
                    title = it.optString("title"),
                    artist = artist ?: show ?: "",
                    album = "▶ Video" + when {
                        show != null && episode > 0 -> "  ·  S%02dE%02d".format(season, episode)
                        year > 0 -> "  ·  $year"
                        else -> ""
                    },
                    albumArtist = "",
                    year = if (year > 0) year.toString() else "",
                    rating = 0.0,
                    favorite = it.optBoolean("favorite"),
                    banned = false,
                )
            }
            return PlayerState(
                connected = o.optBoolean("connected"),
                engine = o.optString("engine"),
                source = o.optString("source", "none"),
                state = o.optString("state", "stopped"),
                positionMs = o.optLong("position"),
                durationMs = o.optLong("duration"),
                volume = o.optInt("volume"),
                muted = o.optBoolean("muted"),
                shuffle = o.optBoolean("shuffle"),
                repeat = o.optString("repeat", "none"),
                track = videoTrack ?: t?.let {
                    NowTrack(
                        url = it.optString("url"),
                        title = it.optString("title"),
                        artist = it.optString("artist"),
                        album = it.optString("album"),
                        albumArtist = it.optString("albumArtist"),
                        year = it.optString("year"),
                        rating = it.optDouble("rating", 0.0).let { r -> if (r.isNaN()) 0.0 else r },
                        favorite = it.optBoolean("favorite"),
                        banned = it.optBoolean("banned"),
                    )
                },
                cover = if (o.isNull("cover")) null else o.optString("cover").ifEmpty { null },
                streamId = v?.optString("streamId").orEmpty(),
                receivedAt = now,
            )
        }
    }
}

data class LyricWord(val timeMs: Long, val text: String)

data class LyricLine(val timeMs: Long, val text: String, val words: List<LyricWord>)

data class LyricsDoc(val url: String, val found: Boolean, val synced: Boolean, val source: String, val lines: List<LyricLine>) {
    /** The line sung at this time (-1: before the first). */
    fun indexAt(ms: Long): Int {
        if (!synced) return -1
        var at = -1
        for (i in lines.indices) {
            val t = lines[i].timeMs
            if (t < 0) continue
            if (t <= ms) at = i else break
        }
        return at
    }

    /** As lyrics text again: synced lines with their times ([mm:ss.xx]), plain ones as they are. */
    fun toText(): String = lines.joinToString("\n") { l ->
        if (synced && l.timeMs >= 0) "[" + stamp(l.timeMs) + "]" + l.text else l.text
    }

    companion object {
        /** A time as lyrics write it: mm:ss.xx. */
        fun stamp(ms: Long): String {
            val t = ms.coerceAtLeast(0)
            return "%02d:%02d.%02d".format(t / 60000, (t / 1000) % 60, (t % 1000) / 10)
        }

        fun from(o: JSONObject): LyricsDoc {
            val a = o.optJSONArray("lines") ?: JSONArray()
            val lines = (0 until a.length()).mapNotNull { i ->
                val l = a.optJSONObject(i) ?: return@mapNotNull null
                val w = l.optJSONArray("words")
                val words = if (w == null) emptyList() else (0 until w.length()).mapNotNull { j ->
                    w.optJSONObject(j)?.let { LyricWord(it.optLong("t"), it.optString("text")) }
                }
                LyricLine(l.optLong("t", -1), l.optString("text"), words)
            }
            return LyricsDoc(o.optString("url"), o.optBoolean("found"), o.optBoolean("synced"), o.optString("source"), lines)
        }
    }
}

data class Playlist(val url: String, val name: String)

data class QueuePage(val offset: Int, val current: Int, val hasMore: Boolean, val tracks: List<Track>)

/** A computer that answered the phone's "where are you?" on the home network. */
data class FoundPc(val host: String, val port: Int, val name: String, val version: String, val pairing: Boolean)

/**
 * One file to download, from /api/phone/manifest. base: the start of rel that is the category's folder on the PC
 * ("Música/Clássica"), and category: which one (PC 2.0.31 and later), so the phone can name that folder its own way.
 */
data class ManifestFile(
    val path: String,
    val rel: String,
    val size: Long,
    val mtime: Long,
    val kind: String,
    val base: String = "",
    val category: String = "",
)

/** The PC's colors and the mini player's background (/api/phone/info › theme). */
data class PcTheme(
    val accent: Long,
    val text: Long,
    val secondary: Long,
    val dim: Long,
    val accentFromAlbum: Boolean,
    val miniBackground: String,
    val miniDim: Float,
) {
    companion object {
        private fun color(hex: String, fallback: Long): Long =
            runCatching { 0xFF000000L or hex.removePrefix("#").toLong(16) }.getOrDefault(fallback)

        fun from(o: JSONObject?): PcTheme? {
            if (o == null) return null
            return PcTheme(
                accent = color(o.optString("accent"), 0xFF3AA0FF),
                text = color(o.optString("text"), 0xFFF2F2F5),
                secondary = color(o.optString("secondary"), 0xFFB9BBC4),
                dim = color(o.optString("dim"), 0xFF7C7E88),
                accentFromAlbum = o.optBoolean("accentFromAlbum"),
                miniBackground = o.optString("miniBackground", "cover"),
                miniDim = o.optDouble("miniDim", 0.55).toFloat(),
            )
        }
    }
}

/** A song in the queue, with a key of its own (the same song can be in the queue twice) for dragging it. */
data class QueueItem(val id: Long, val index: Int, val track: Track)


/** A video in the PC's video library (the phone's Videos page) (PC 2.18). */
data class VideoEntry(
    val id: String,
    val title: String,
    val kind: String,
    val artist: String?,
    val show: String?,
    val collection: String?,
    /** Videos joined into one entry (the two discs of one DVD): played from inside it. */
    val set: String?,
    val year: Int?,
    val season: Int?,
    val episode: Int?,
    val episodeTitle: String?,
    val runtimeMin: Int?,
    val inProgress: Boolean,
    val watched: Boolean,
    val hasPoster: Boolean,
) {
    /** Which of the page's tabs it's in. */
    val tab: String
        get() = when (kind) {
            "MusicVideo" -> "music"
            "Live" -> "live"
            "MusicDvd", "Disc" -> "dvd"
            "Movie" -> "movies"
            "Episode", "Anime" -> if (show != null) "shows" else "other"
            else -> "other"
        }

    /** What it's grouped under: the artist (music), the show ("" = no group: films, listed as they are). */
    val group: String
        get() = when (tab) {
            "shows" -> show.orEmpty()
            "movies" -> ""
            else -> artist ?: show ?: ""
        }

    companion object {
        private fun org.json.JSONObject.str(name: String): String? = if (isNull(name)) null else optString(name).ifBlank { null }
        private fun org.json.JSONObject.int(name: String): Int? = if (isNull(name) || !has(name)) null else optInt(name)

        fun from(o: org.json.JSONObject) = VideoEntry(
            id = o.optString("id"),
            title = o.str("displayTitle") ?: o.str("title") ?: "",
            kind = o.optString("kind"),
            artist = o.str("artist"),
            show = o.str("show"),
            collection = o.str("collection"),
            set = o.str("set"),
            year = o.int("year"),
            season = o.int("season"),
            episode = o.int("episode"),
            episodeTitle = o.str("episodeTitle"),
            runtimeMin = o.int("runtimeMin"),
            inProgress = o.optBoolean("inProgress"),
            watched = o.optBoolean("watched"),
            hasPoster = o.optBoolean("hasPoster"),
        )

        fun list(a: org.json.JSONArray?): List<VideoEntry> =
            if (a == null) emptyList() else (0 until a.length()).mapNotNull { a.optJSONObject(it)?.let(::from) }
    }
}

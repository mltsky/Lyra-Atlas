package com.htpcplayer.remote.data

import java.text.Normalizer

/** An album: its songs in disc and track order. */
data class Album(
    val key: String,
    val title: String,
    val artist: String,
    val year: String,
    val category: String,
    val tracks: List<Track>,
) {
    val coverTrack: String get() = tracks.firstOrNull()?.coverUrl ?: ""
    val favorite: Boolean get() = tracks.isNotEmpty() && tracks.all { it.favorite }

    /** Its kind in a word: modern's genre, a soundtrack's medium (Game, Movie, TV show…), a classical work's form. */
    val kind: String
        get() = when (category) {
            "soundtracks" -> tracks.map { it.soundtrackType }.firstOrNull { it.isNotBlank() }.orEmpty()
            else -> tracks.map { it.genre.split(';', ',').first().trim() }.filter { it.isNotEmpty() }
                .groupingBy { it.lowercase() }.eachCount().maxByOrNull { it.value }?.key
                ?.let { k -> tracks.map { it.genre.split(';', ',').first().trim() }.first { it.lowercase() == k } }.orEmpty()
        }
}

/** An artist (a composer in Classical, a franchise in Soundtracks) and the albums with their songs. */
data class ArtistGroup(val name: String, val albums: List<Album>, val trackCount: Int) {
    val coverTrack: String get() = albums.firstOrNull()?.coverTrack ?: ""
}

/** For sorting and searching: lower case, no accents ("Café" → "cafe"). */
fun plain(text: String): String =
    Normalizer.normalize(text, Normalizer.Form.NFD).replace(Regex("\\p{Mn}+"), "").lowercase().trim()

private fun sortKey(text: String): String {
    val p = plain(text)
    return if (p.startsWith("the ")) p.substring(4) else p
}

/** One category's songs, grouped like the mini player's library: artists, albums and songs. */
class CategoryIndex(val category: String, all: List<Track>) {
    val tracks: List<Track> = all.sortedWith(
        compareBy<Track>({ sortKey(it.shownAlbumArtist) }, { it.year }, { sortKey(it.album) }, { it.disc }, { it.track }, { sortKey(it.title) })
    )

    val albums: List<Album>
    val artists: List<ArtistGroup>
    /** Also the soundtracks marked "Not part of a franchise" (their pages still open, from a song's menu). */
    private val allArtists: List<ArtistGroup>
    /** Classical: the works (each with its recordings and movements), as albums of their own. */
    val works: List<Album>
    private val albumsByKey: Map<String, Album>
    private val worksByKey: Map<String, Album>

    init {
        val grouped = LinkedHashMap<String, MutableList<Track>>()
        for (t in tracks) grouped.getOrPut(albumKey(t)) { mutableListOf() }.add(t)
        albums = grouped.map { (key, songs) ->
            val first = songs.first()
            val ordered = songs.sortedWith(compareBy<Track>({ it.disc }, { it.track }, { sortKey(it.title) }))
            Album(
                key = key,
                title = first.album.ifBlank { folderName(first.url) },
                artist = first.shownAlbumArtist,
                year = songs.map { it.year }.firstOrNull { it.isNotBlank() } ?: "",
                category = category,
                tracks = ordered,
            )
        }.sortedWith(compareBy<Album>({ sortKey(it.artist) }, { it.year }, { sortKey(it.title) }))
        albumsByKey = albums.associateBy { it.key }

        // an album can be under several names (an album with three composers is under each)
        val byName = LinkedHashMap<String, Pair<String, LinkedHashSet<String>>>()
        val counts = HashMap<String, Int>()
        for (t in tracks) {
            for (name in groupNames(t)) {
                val k = plain(name)
                byName.getOrPut(k) { name to LinkedHashSet() }.second.add(albumKey(t))
                counts[k] = (counts[k] ?: 0) + 1
            }
        }
        allArtists = byName.map { (k, v) ->
            ArtistGroup(v.first, v.second.mapNotNull { albumsByKey[it] }, counts[k] ?: 0)
        }.sortedBy { sortKey(it.name) }
        // Franchises: a title marked "Not part of a franchise" isn't listed (as in the PC's library)
        artists = if (category == "soundtracks") {
            allArtists.filter { g -> g.albums.isEmpty() || !g.albums.all { a -> a.tracks.all { it.standalone } } }
        } else allArtists

        // classical: the works (a song without a WORK tag is a work of its own)
        if (category == "classical") {
            val byWork = LinkedHashMap<String, MutableList<Track>>()
            for (t in tracks) byWork.getOrPut(workKey(t)) { mutableListOf() }.add(t)
            works = byWork.map { (key, songs) ->
                val first = songs.first()
                Album(
                    key = key,
                    title = first.work.ifBlank { first.title },
                    artist = first.composer.ifBlank { first.shownAlbumArtist },
                    year = songs.map { it.year }.firstOrNull { it.isNotBlank() } ?: "",
                    category = category,
                    // (a work in parts — acts whose numbers start again — in its album's order)
                    tracks = songs.sortedWith(compareBy<Track>({ sortKey(it.album) }, { it.disc }, { if (it.section.isNotEmpty()) 0 else it.movement }, { it.track })),
                )
            }.sortedWith(compareBy<Album>({ sortKey(it.artist) }, { sortKey(it.title) }))
        } else {
            works = emptyList()
        }
        worksByKey = works.associateBy { it.key }
    }

    fun album(key: String): Album? = albumsByKey[key] ?: worksByKey[key]

    fun artist(name: String): ArtistGroup? {
        val k = plain(name)
        return allArtists.firstOrNull { plain(it.name) == k }
    }

    /** The names a song is listed under in the first tab. */
    private fun groupNames(t: Track): List<String> {
        val name = when (category) {
            "classical" -> t.composer.ifBlank { t.shownAlbumArtist }
            // a franchise, else what it is the soundtrack for, else the album itself (never the album's artist)
            "soundtracks" -> t.franchise.ifBlank { t.soundtrackFor.ifBlank { t.album.ifBlank { t.shownAlbumArtist } } }
            else -> t.shownAlbumArtist
        }
        return name.split(";").map { it.trim() }.filter { it.isNotEmpty() }.ifEmpty { listOf("—") }
    }

    /** The works that match every word (classical). */
    fun searchWorks(query: String): List<Album> {
        val words = plain(query).split(' ').filter { it.isNotEmpty() }
        if (words.isEmpty()) return works
        return works.filter { w -> plain(w.title + " " + w.artist).let { text -> words.all { text.contains(it) } } }
    }

    /** Matches every word, in names, titles, albums, composers and franchises. */
    fun search(query: String): Triple<List<ArtistGroup>, List<Album>, List<Track>> {
        val words = plain(query).split(' ').filter { it.isNotEmpty() }
        if (words.isEmpty()) return Triple(artists, albums, tracks)
        fun has(vararg parts: String): Boolean {
            val text = plain(parts.joinToString(" "))
            return words.all { text.contains(it) }
        }
        val songs = tracks.filter { has(it.title, it.artist, it.album, it.albumArtist, it.composer, it.work, it.franchise, it.soundtrackFor) }
        val albumHits = albums.filter { a -> has(a.title, a.artist, a.year, a.tracks.firstOrNull()?.franchise ?: "", a.tracks.firstOrNull()?.soundtrackFor ?: "") }
        val artistHits = artists.filter { has(it.name) }
        return Triple(artistHits, albumHits, songs)
    }

    companion object {
        fun albumKey(t: Track): String =
            if (t.album.isBlank()) "dir:" + plain(t.url.substringBeforeLast('\\').substringBeforeLast('/'))
            else plain(t.shownAlbumArtist) + "\u0001" + plain(t.album)

        fun workKey(t: Track): String =
            "work:" + plain(t.composer.ifBlank { t.shownAlbumArtist }) + "\u0001" + plain(t.work.ifBlank { t.title })

        fun folderName(url: String): String =
            url.substringBeforeLast('\\').substringBeforeLast('/').substringAfterLast('\\').substringAfterLast('/')
    }
}

/** The PC's whole library, by category. */
class LibraryIndex(val all: List<Track>) {
    val byUrl: Map<String, Track> = all.associateBy { it.url }
    private val indexes = HashMap<String, CategoryIndex>()

    /** Modern always; Classical and Soundtracks when they have songs. */
    val categories: List<String> = listOf("modern", "classical", "soundtracks").filter { c -> c == "modern" || all.any { it.category == c } }

    @Synchronized
    fun category(c: String): CategoryIndex = indexes.getOrPut(c) { CategoryIndex(c, all.filter { it.category == c }) }

    /** Groups every category now (off the screen's thread), so opening one doesn't wait. */
    fun prepare(): LibraryIndex {
        for (c in categories) category(c)
        return this
    }
}

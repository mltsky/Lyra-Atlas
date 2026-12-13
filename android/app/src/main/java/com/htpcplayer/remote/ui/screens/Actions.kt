package com.htpcplayer.remote.ui.screens

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.PlaylistAdd
import androidx.compose.material.icons.rounded.Album
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.FavoriteBorder
import androidx.compose.material.icons.rounded.Person
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.QueuePlayNext
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.res.stringResource
import coil.compose.AsyncImage
import com.htpcplayer.remote.R
import com.htpcplayer.remote.ui.corner
import com.htpcplayer.remote.data.Album
import com.htpcplayer.remote.data.ArtistGroup
import com.htpcplayer.remote.data.CategoryIndex
import com.htpcplayer.remote.data.Track
import com.htpcplayer.remote.ui.Cover
import com.htpcplayer.remote.ui.MenuAction
import com.htpcplayer.remote.ui.Page
import com.htpcplayer.remote.ui.RemoteViewModel
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width

/** At most this many songs are sent to play at once (the ones around the song chosen). */
private const val PlayWindow = 500

/** Plays a list from a song: the list (or the part around it, for a long one). */
fun playFrom(vm: RemoteViewModel, list: List<Track>, index: Int) {
    if (list.isEmpty()) return
    if (list.size <= PlayWindow) {
        vm.play(list, index)
        return
    }
    val from = (index - 50).coerceAtLeast(0)
    val part = list.subList(from, (from + PlayWindow).coerceAtMost(list.size))
    vm.play(part, index - from)
}

@Composable
fun trackActions(vm: RemoteViewModel, track: Track, showAlbum: Boolean = true, showArtist: Boolean = true, playing: Boolean = false): List<MenuAction> {
    val t = vm.known(track)
    val playText = stringResource(R.string.play)
    val nextText = stringResource(R.string.play_next)
    val addText = stringResource(R.string.add_to_queue)
    val albumText = stringResource(R.string.go_to_album)
    val artistText = stringResource(R.string.go_to_artist)
    val composerText = stringResource(R.string.go_to_composer)
    val franchiseText = stringResource(R.string.go_to_franchise)
    val favText = stringResource(if (t.favorite) R.string.unfavorite else R.string.favorite)
    val downloadText = stringResource(R.string.download)
    return buildList {
        // the song playing: no "play", "play next" or "add to the queue" (it is already playing)
        if (!playing) {
            add(MenuAction(playText, Icons.Rounded.PlayArrow) { vm.play(listOf(t)) })
            add(MenuAction(nextText, Icons.Rounded.QueuePlayNext) { vm.enqueue(listOf(t), "next") })
            add(MenuAction(addText, Icons.AutoMirrored.Rounded.PlaylistAdd) { vm.enqueue(listOf(t), "last") })
        }
        if (showAlbum && t.album.isNotBlank()) add(MenuAction(albumText, Icons.Rounded.Album) { vm.go(Page.Album(t.category, CategoryIndex.albumKey(t))) })
        if (showArtist && t.shownAlbumArtist.isNotBlank()) add(MenuAction(artistText, Icons.Rounded.Person) { vm.go(Page.Artist(t.category, t.shownAlbumArtist)) })
        // classical: its composer's page; a soundtrack: its franchise's (as the library lists them)
        if (t.category == "classical" && t.composer.isNotBlank()) {
            add(MenuAction(composerText, Icons.Rounded.Person) { vm.go(Page.Artist("classical", t.composer)) })
        }
        if (t.category == "soundtracks") {
            val franchise = t.franchise.ifBlank { t.soundtrackFor.ifBlank { t.album } }
            if (franchise.isNotBlank()) add(MenuAction(franchiseText, Icons.Rounded.Album) { vm.go(Page.Artist("soundtracks", franchise)) })
        }
        add(MenuAction(favText, if (t.favorite) Icons.Rounded.FavoriteBorder else Icons.Rounded.Favorite) { vm.favoriteTrack(t, !t.favorite) })
        add(MenuAction(downloadText, Icons.Rounded.Download) { vm.download(t.title, listOf(t)) })
    }
}

@Composable
fun albumActions(vm: RemoteViewModel, a: Album, showArtist: Boolean = true): List<MenuAction> {
    val playText = stringResource(R.string.play)
    val shuffleText = stringResource(R.string.play_shuffled)
    val nextText = stringResource(R.string.play_next)
    val addText = stringResource(R.string.add_to_queue)
    val artistText = stringResource(R.string.go_to_artist)
    val downloadText = stringResource(R.string.download)
    return buildList {
        add(MenuAction(playText, Icons.Rounded.PlayArrow) { vm.play(a.tracks) })
        add(MenuAction(shuffleText, Icons.Rounded.Shuffle) { vm.enqueue(a.tracks, "shuffle") })
        add(MenuAction(nextText, Icons.Rounded.QueuePlayNext) { vm.enqueue(a.tracks, "next") })
        add(MenuAction(addText, Icons.AutoMirrored.Rounded.PlaylistAdd) { vm.enqueue(a.tracks, "last") })
        if (showArtist) add(MenuAction(artistText, Icons.Rounded.Person) { vm.go(Page.Artist(a.category, a.artist)) })
        add(MenuAction(downloadText, Icons.Rounded.Download) { vm.download(a.title, a.tracks) })
    }
}

@Composable
fun artistActions(vm: RemoteViewModel, g: ArtistGroup): List<MenuAction> {
    val tracks = g.albums.flatMap { it.tracks }
    val playText = stringResource(R.string.play_all)
    val shuffleText = stringResource(R.string.play_shuffled)
    val addText = stringResource(R.string.add_to_queue)
    val downloadText = stringResource(R.string.download_all)
    return listOf(
        MenuAction(playText, Icons.Rounded.PlayArrow) { playFrom(vm, tracks, 0) },
        MenuAction(shuffleText, Icons.Rounded.Shuffle) { vm.enqueue(tracks.take(2000), "shuffle") },
        MenuAction(addText, Icons.AutoMirrored.Rounded.PlaylistAdd) { vm.enqueue(tracks.take(2000), "last") },
        MenuAction(downloadText, Icons.Rounded.Download) { vm.download(g.name, tracks) },
    )
}

/**
 * An artist's picture: the photo downloaded on the PC, over the first album's cover (shown when there is no photo,
 * as with franchises and many composers).
 */
@Composable
fun ArtistPicture(vm: RemoteViewModel, g: ArtistGroup, category: String, modifier: Modifier = Modifier, big: Boolean = false) {
    // the shape chosen in the settings: circle, squircle or square
    val shape = when (vm.prefs.artistShape) {
        "circle" -> androidx.compose.foundation.shape.CircleShape
        "square" -> RoundedCornerShape(corner(4.dp))
        else -> RoundedCornerShape(percent = (28 * com.htpcplayer.remote.ui.LocalCornerScale.current).toInt())
    }
    Box(modifier.clip(shape)) {
        Cover(if (g.coverTrack.isNotEmpty()) vm.artUrl(g.coverTrack, big) else null, Modifier.fillMaxSize(), corner = 0.dp)
        // a franchise: its own picture (franchise-*, soundtrack-* beside its songs), over the cover, when it has one
        val firstSong = g.albums.firstOrNull()?.tracks?.firstOrNull()?.url
        if (category == "soundtracks" && firstSong != null) {
            AsyncImage(
                model = vm.api.franchiseIconUrl(firstSong, vm.coverSize(big)),
                contentDescription = null,
                contentScale = ContentScale.Crop,
                modifier = Modifier.fillMaxSize(),
            )
        }
        if (category != "soundtracks") {
            AsyncImage(
                model = vm.api.artistArtUrl(g.name, vm.coverSize(big)),
                contentDescription = null,
                contentScale = ContentScale.Crop,
                modifier = Modifier.fillMaxSize(),
            )
        }
    }
}

/** A page's button (Play, Shuffle, Download…): white, on a card a little darker than what is behind it (or none, in the settings). */
@Composable
fun PageButton(icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, modifier: Modifier = Modifier, onClick: () -> Unit) {
    val cards = com.htpcplayer.remote.ui.LocalPageButtonCards.current
    androidx.compose.foundation.layout.Row(
        modifier
            .clip(RoundedCornerShape(corner(10.dp)))
            .background(if (cards) androidx.compose.ui.graphics.Color.Black.copy(alpha = 0.34f) else androidx.compose.ui.graphics.Color.Transparent)
            .clickable(onClick = onClick)
            .padding(horizontal = 14.dp, vertical = 10.dp),
        verticalAlignment = androidx.compose.ui.Alignment.CenterVertically,
    ) {
        com.htpcplayer.remote.ui.Icon(icon, null, tint = com.htpcplayer.remote.ui.Pal.Text, modifier = Modifier.size(19.dp))
        androidx.compose.foundation.layout.Spacer(Modifier.width(7.dp))
        androidx.compose.material3.Text(label, color = com.htpcplayer.remote.ui.Pal.Text, fontSize = 14.sp, maxLines = 1)
    }
}

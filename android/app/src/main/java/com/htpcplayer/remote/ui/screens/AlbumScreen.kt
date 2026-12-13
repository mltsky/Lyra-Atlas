package com.htpcplayer.remote.ui.screens

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material3.IconButton
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import com.htpcplayer.remote.ui.ActionsMenu
import com.htpcplayer.remote.ui.Icon
import com.htpcplayer.remote.ui.fadeTop
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.ui.Cover
import com.htpcplayer.remote.ui.EmptyNote
import com.htpcplayer.remote.ui.ListRow
import com.htpcplayer.remote.ui.LocalAccent
import com.htpcplayer.remote.ui.Page
import com.htpcplayer.remote.ui.PageFrame
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteViewModel
import com.htpcplayer.remote.ui.SectionTitle

/** An album: its cover, Play · Shuffle · Download, and its songs (by disc). */
@Composable
fun AlbumScreen(vm: RemoteViewModel, page: Page.Album) {
    val library by vm.library.collectAsStateWithLifecycle()
    val playingNow by vm.playingUrl.collectAsStateWithLifecycle()
    val album = library?.category(page.category)?.album(page.key)
    val accent = LocalAccent.current

    var options by remember { mutableStateOf(false) }
    PageFrame(
        if (vm.prefs.pageTitleBar) album?.title ?: stringResource(R.string.album) else "",
        vm,
        actions = {
            // ⋮: the album's actions (as a long press on it in the library)
            if (album != null) {
                Box {
                    IconButton(onClick = { options = true }) { Icon(Icons.Rounded.MoreVert, stringResource(R.string.more), tint = Pal.Secondary) }
                    ActionsMenu(options, { options = false }, albumActions(vm, album))
                }
            }
        },
    ) {
        if (album == null) {
            EmptyNote(stringResource(if (library == null) R.string.library_loading else R.string.not_found))
            return@PageFrame
        }
        val playingUrl = playingNow
        val discs = album.tracks.map { it.disc }.distinct()
        val workHeads = album.category == "classical" && album.tracks.map { workOf(it) }.filter { it.isNotEmpty() }.distinctBy { it.lowercase() }.size >= 2
        // the top fades only once the page is scrolled (not over the cover at the start)
        val listState = androidx.compose.foundation.lazy.rememberLazyListState()
        val scrolled = remember { androidx.compose.runtime.derivedStateOf { listState.firstVisibleItemIndex > 0 || listState.firstVisibleItemScrollOffset > 0 } }
        val fade = androidx.compose.animation.core.animateFloatAsState(if (scrolled.value) 1f else 0f, label = "fadeTop")
        LazyColumn(Modifier.fillMaxSize().fadeTop { fade.value }, state = listState) {
            item(key = "head") {
                Column(Modifier.fillMaxWidth().padding(horizontal = 22.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                    Cover(vm.artUrl(album.coverTrack, big = true), Modifier.fillMaxWidth(0.62f).widthIn(max = 320.dp).aspectRatio(1f), corner = 8.dp)
                    Spacer(Modifier.height(14.dp))
                    Text(album.title, color = Pal.Text, fontSize = 21.sp, fontWeight = FontWeight.SemiBold, fontFamily = com.htpcplayer.remote.ui.LocalTitleFont.current, textAlign = TextAlign.Center)
                    Text(
                        album.artist,
                        color = Pal.Text,
                        fontSize = 15.sp,
                        textAlign = TextAlign.Center,
                        modifier = Modifier.clickable { vm.go(Page.Artist(album.category, album.artist)) }.padding(top = 2.dp),
                    )
                    val first = album.tracks.firstOrNull()
                    val classical = album.category == "classical"
                    val details = listOf(
                        album.year,
                        // classical: the composer's period and the genre (the kind of work: Opera, Symphony, Passion…)
                        if (classical) first?.period.orEmpty() else "",
                        if (classical) first?.genre?.substringBefore(';')?.substringBefore(',')?.trim().orEmpty() else "",
                        // (asked: the album's kind — its genre, a soundtrack's medium — instead of the songs' count)
                        workShape(album.tracks) ?: if (vm.prefs.albumKind && !classical && album.kind.isNotEmpty()) album.kind else stringResource(R.string.n_songs, album.tracks.size),
                        first?.franchise?.takeIf { album.category == "soundtracks" } ?: "",
                        first?.releaseType ?: "",
                    ).filter { it.isNotBlank() }.joinToString("  ·  ")
                    if (vm.prefs.pageDetails) Text(details, color = Pal.Dim, fontSize = 13.sp, textAlign = TextAlign.Center, modifier = Modifier.padding(top = 2.dp))
                    Spacer(Modifier.height(14.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        PageButton(Icons.Rounded.PlayArrow, stringResource(R.string.play)) { vm.play(album.tracks) }
                        PageButton(Icons.Rounded.Shuffle, stringResource(R.string.shuffle)) { vm.enqueue(album.tracks, "shuffle") }
                        PageButton(Icons.Rounded.Download, stringResource(R.string.download)) { vm.download(album.title, album.tracks) }
                    }
                    Spacer(Modifier.height(10.dp))
                }
            }
            val isWork = page.key.startsWith("work:")
            itemsIndexed(album.tracks, key = { _, t -> t.url }) { i, t ->
                if (isWork) {
                    // a work: its movements (numbers), with the album (recording) and who plays it, and its parts (acts)
                    val newAlbum = i == 0 || album.tracks[i - 1].album != t.album
                    val newPart = t.section.isNotEmpty() && (newAlbum || !album.tracks[i - 1].section.equals(t.section, ignoreCase = true))
                    Column {
                        if (newAlbum && album.tracks.map { it.album }.distinct().size > 1) SectionTitle(t.album.ifBlank { "—" })
                        if (newPart) PartTitle(t.section)
                        ListRow(
                            title = t.movementName.ifBlank { t.title },
                            subtitle = listOf(t.conductor, t.artist).filter { it.isNotBlank() }.distinct().joinToString(" · "),
                            leading = if (t.movement > 0) pieceNumber(t.movement, t.itemNoun) else "${i + 1}",
                            trailing = t.length.ifBlank { null },
                            loved = t.favorite,
                            marked = t.url == playingUrl,
                            actions = trackActions(vm, t),
                        ) { vm.play(album.tracks, i) }
                    }
                    return@itemsIndexed
                }
                val newDisc = discs.size > 1 && (i == 0 || album.tracks[i - 1].disc != t.disc)
                // a classical album with two works or more: each work as a header, its movements under it
                val work = workOf(t)
                val newWork = workHeads && work.isNotEmpty() && (i == 0 || newDisc || !workOf(album.tracks[i - 1]).equals(work, ignoreCase = true))
                val newPart = t.section.isNotEmpty() && (newDisc || newWork || i == 0 || !album.tracks[i - 1].section.equals(t.section, ignoreCase = true))
                Column {
                    if (newDisc) {
                        SectionTitle(t.discName.ifBlank { stringResource(R.string.disc_n, t.disc) })
                    }
                    if (newWork) WorkTitle(work)
                    if (newPart && !t.discName.equals(t.section, ignoreCase = true)) PartTitle(t.section)
                    ListRow(
                        title = if (workHeads && work.isNotEmpty()) t.movementName.ifBlank { t.title } else t.title,
                        subtitle = if (t.artist.isNotBlank() && t.artist != album.artist) t.artist else "",
                        leading = if (t.track > 0) t.track.toString() else "${i + 1}",
                        trailing = t.length.ifBlank { null },
                        loved = t.favorite,
                        marked = t.url == playingUrl,
                        actions = trackActions(vm, t, showAlbum = false),
                    ) { vm.play(album.tracks, i) }
                }
            }
            item(key = "end") { Spacer(Modifier.height(24.dp)) }
        }
    }
}

/** A song's work, when it's in one (not a title that only became its own "work"). */
private fun workOf(t: com.htpcplayer.remote.data.Track): String =
    if (t.work.isNotEmpty() && !t.work.equals(t.title.trim(), ignoreCase = true)) t.work else ""

/** A work's name as a header over its movements (a classical album with several works). */
@Composable
private fun WorkTitle(text: String) {
    Text(
        text, color = Pal.Text, fontSize = 14.sp, fontWeight = androidx.compose.ui.text.font.FontWeight.SemiBold,
        modifier = Modifier.padding(start = 22.dp, end = 22.dp, top = 14.dp, bottom = 2.dp),
    )
}

/** A big work's part or act ("Part One", "Act II"): a smaller header between its numbers. */
@Composable
private fun PartTitle(text: String) {
    Text(
        text, color = Pal.Secondary, fontSize = 13.sp, fontStyle = androidx.compose.ui.text.font.FontStyle.Italic,
        modifier = Modifier.padding(start = 22.dp, end = 22.dp, top = 10.dp, bottom = 2.dp),
    )
}

/** A piece's number as its kind writes it: movements in Roman numerals, numbers and songs in figures. */
private fun pieceNumber(n: Int, itemNoun: String): String {
    if (itemNoun.isNotEmpty() && itemNoun != "movement" || n > 39) return n.toString()
    val tens = arrayOf("", "X", "XX", "XXX")
    val ones = arrayOf("", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX")
    return tens[n / 10] + ones[n % 10]
}

/** How a work is built, in its kind's words ("2 parts · 68 numbers", "4 movements"); null when it isn't a work. */
@Composable
private fun workShape(tracks: List<com.htpcplayer.remote.data.Track>): String? {
    val first = tracks.firstOrNull() ?: return null
    if (first.work.isEmpty() || first.itemNoun.isEmpty()) return null
    val one = tracks.filter { it.album == first.album }   // (one recording)
    val parts = one.map { it.section }.filter { it.isNotEmpty() }.distinctBy { it.lowercase() }.size
    val pieces = androidx.compose.ui.res.stringResource(
        when (first.itemNoun) { "number" -> R.string.n_numbers; "song" -> R.string.n_work_songs; else -> R.string.n_movements }, one.size,
    )
    if (parts < 2) return pieces
    val sections = androidx.compose.ui.res.stringResource(if (first.sectionNoun == "act") R.string.n_acts else R.string.n_parts, parts)
    return "$sections · $pieces"
}

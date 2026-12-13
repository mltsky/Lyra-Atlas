package com.htpcplayer.remote.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.htpcplayer.remote.ui.fadeTop
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.data.ArtistGroup
import com.htpcplayer.remote.data.plain
import com.htpcplayer.remote.ui.EmptyNote
import com.htpcplayer.remote.ui.Page
import com.htpcplayer.remote.ui.PageFrame
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteViewModel

/** An artist (composer, franchise): the picture, Play all · Shuffle · Download all, and the albums. */
@Composable
fun ArtistScreen(vm: RemoteViewModel, page: Page.Artist) {
    val library by vm.library.collectAsStateWithLifecycle()
    val playingNow by vm.playingUrl.collectAsStateWithLifecycle()
    val group: ArtistGroup? = remember(library, page) {
        val cat = library?.category(page.category) ?: return@remember null
        // by its group (composer, franchise) or else by the albums' artist
        cat.artist(page.name) ?: run {
            val k = plain(page.name)
            val albums = cat.albums.filter { plain(it.artist) == k }
            if (albums.isEmpty()) null else ArtistGroup(page.name, albums, albums.sumOf { it.tracks.size })
        }
    }

    var options by remember { mutableStateOf(false) }
    PageFrame(
        if (vm.prefs.pageTitleBar) page.name else "",
        vm,
        actions = {
            // ⋮: the artist's actions (as a long press on it in the library)
            if (group != null) {
                androidx.compose.foundation.layout.Box {
                    androidx.compose.material3.IconButton(onClick = { options = true }) {
                        com.htpcplayer.remote.ui.Icon(Icons.Rounded.MoreVert, stringResource(R.string.more), tint = Pal.Secondary)
                    }
                    com.htpcplayer.remote.ui.ActionsMenu(options, { options = false }, artistActions(vm, group))
                }
            }
        },
    ) {
        if (group == null) {
            EmptyNote(stringResource(if (library == null) R.string.library_loading else R.string.not_found))
            return@PageFrame
        }
        val tracks = group.albums.flatMap { it.tracks }
        val playingUrl = playingNow
        val gridState = androidx.compose.foundation.lazy.grid.rememberLazyGridState()
        val scrolled = remember { androidx.compose.runtime.derivedStateOf { gridState.firstVisibleItemIndex > 0 || gridState.firstVisibleItemScrollOffset > 0 } }
        val fade = androidx.compose.animation.core.animateFloatAsState(if (scrolled.value) 1f else 0f, label = "fadeTop")
        LazyVerticalGrid(
            state = gridState,
            columns = GridCells.Adaptive(gridCell(vm)),
            contentPadding = PaddingValues(12.dp),
            modifier = Modifier.fillMaxSize().fadeTop { fade.value },
        ) {
            item(span = { GridItemSpan(maxLineSpan) }, key = "head") {
                Column(Modifier.fillMaxWidth().padding(bottom = 10.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                    ArtistPicture(vm, group, page.category, Modifier.size(150.dp), big = true)
                    Spacer(Modifier.height(12.dp))
                    Text(group.name, color = Pal.Text, fontSize = 22.sp, fontWeight = FontWeight.SemiBold, fontFamily = com.htpcplayer.remote.ui.LocalTitleFont.current, textAlign = TextAlign.Center)
                    if (vm.prefs.pageDetails) {
                        Text(
                            if (group.albums.size == 1) stringResource(R.string.one_album_songs, group.trackCount)
                            else stringResource(R.string.albums_songs, group.albums.size, group.trackCount),
                            color = Pal.Dim,
                            fontSize = 13.sp,
                        )
                    }
                    Spacer(Modifier.height(12.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        PageButton(Icons.Rounded.PlayArrow, stringResource(R.string.play_all)) { playFrom(vm, tracks, 0) }
                        PageButton(Icons.Rounded.Shuffle, stringResource(R.string.shuffle)) { vm.enqueue(tracks.take(2000), "shuffle") }
                        PageButton(Icons.Rounded.Download, stringResource(R.string.download)) { vm.download(group.name, tracks) }
                    }
                }
            }
            items(group.albums, key = { it.key }) { a ->
                AlbumCell(vm, a, playingUrl != null && a.tracks.any { it.url == playingUrl }, showArtist = a.artist != group.name)
            }
        }
    }
}

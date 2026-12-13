package com.htpcplayer.remote.ui.screens

import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.scrollBy
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.input.pointer.PointerEventPass
import kotlinx.coroutines.launch
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.rounded.DragHandle
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.FavoriteBorder
import androidx.compose.material.icons.rounded.ClearAll
import androidx.compose.material.icons.rounded.DeleteSweep
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material.icons.rounded.RemoveCircleOutline
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.zIndex
import com.htpcplayer.remote.data.QueueItem
import com.htpcplayer.remote.data.QueuePage
import com.htpcplayer.remote.ui.LocalAccent
import com.htpcplayer.remote.ui.MenuAction
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.PlaylistPlay
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Shuffle
import com.htpcplayer.remote.ui.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import androidx.compose.foundation.shape.RoundedCornerShape
import com.htpcplayer.remote.ui.corner
import com.htpcplayer.remote.ui.songPicture
import com.htpcplayer.remote.ui.Cover
import com.htpcplayer.remote.ui.EmptyNote
import com.htpcplayer.remote.ui.ListRow
import com.htpcplayer.remote.ui.Page
import com.htpcplayer.remote.ui.PageFrame
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteViewModel

/**
 * The queue: the song playing marked; a tap plays that one. Drag a song by its handle (≡) to move it: the PC's queue
 * follows when the finger is lifted.
 */
@Composable
fun QueueScreen(vm: RemoteViewModel) {
    val queue by vm.queue.collectAsStateWithLifecycle()
    LaunchedEffect(Unit) { vm.loadQueue() }   // and again when the song changes (RemoteViewModel.applyState)

    PageFrame(
        stringResource(R.string.queue),
        vm,
        actions = {
            IconButton(onClick = { vm.loadQueue() }) { Icon(Icons.Rounded.Refresh, stringResource(R.string.refresh), tint = Pal.Secondary) }
            // ⋮: clear the songs after the one playing, or the whole queue
            var options by remember { mutableStateOf(false) }
            val clearNext = stringResource(R.string.queue_clear_next)
            val clearAll = stringResource(R.string.queue_clear_all)
            if (queue?.tracks?.isNotEmpty() == true) {
                Box {
                    IconButton(onClick = { options = true }) { Icon(Icons.Rounded.MoreVert, stringResource(R.string.more), tint = Pal.Secondary) }
                    com.htpcplayer.remote.ui.ActionsMenu(
                        options,
                        { options = false },
                        listOf(
                            MenuAction(clearNext, Icons.Rounded.ClearAll) { vm.clearQueue(upcoming = true) },
                            MenuAction(clearAll, Icons.Rounded.DeleteSweep) { vm.clearQueue(upcoming = false) },
                        ),
                    )
                }
            }
        },
    ) {
        val q = queue
        when {
            q == null -> EmptyNote(stringResource(R.string.loading))
            q.tracks.isEmpty() -> EmptyNote(stringResource(R.string.queue_empty))
            else -> QueueList(vm, q)
        }
    }
}

/**
 * The queue's list. A song is dragged by its handle (≡): the finger is followed by the list itself (not by the row, which
 * moves while it is dragged), the songs it passes make room, the list scrolls near its edges, and the PC is told on release.
 * While a song is held, a new queue from the PC waits.
 */
@Composable
private fun QueueList(vm: RemoteViewModel, q: QueuePage) {
    val items = remember { mutableStateListOf<QueueItem>() }
    var draggingId by remember { mutableStateOf<Long?>(null) }
    var startPos by remember { mutableIntStateOf(-1) }
    var startOffset by remember { mutableIntStateOf(0) }     // the row's place in the list when it was taken
    var dragged by remember { mutableFloatStateOf(0f) }      // how far the finger went since
    val state = rememberLazyListState()
    val scope = rememberCoroutineScope()
    val density = LocalDensity.current
    val handleFrom = with(density) { 92.dp.toPx() }          // the handle: between 92 and 44 (the heart is before it) dp from the right edge
    val handleTo = with(density) { 44.dp.toPx() }
    val edge = with(density) { 64.dp.toPx() }
    val accent = LocalAccent.current
    val removeText = stringResource(R.string.remove_from_queue)

    // the PC's queue (a new one while a song is held is skipped: the one after the move comes next)
    LaunchedEffect(q) {
        if (draggingId != null) return@LaunchedEffect
        // each song keeps its key from one queue to the next (its file and which time it is in the queue), so a moved song
        // and the one playing don't flash while the list is read again
        val seen = HashMap<String, Int>()
        val fresh = q.tracks.mapIndexed { i, t ->
            val n = seen.merge(t.url, 1, Int::plus) ?: 1
            QueueItem((t.url.hashCode().toLong() shl 16) + n, q.offset + i, vm.known(t))
        }
        if (fresh != items.toList()) {
            items.clear()
            items.addAll(fresh)
        }
    }
    LaunchedEffect(q.current, q.offset) {
        val at = q.current - q.offset
        if (at in q.tracks.indices) state.scrollToItem((at - 2).coerceAtLeast(0))
    }

    fun rowOf(id: Long?) = state.layoutInfo.visibleItemsInfo.firstOrNull { it.key == id }

    /** The held row's offset from where the list places it (the finger's place minus the row's own). */
    fun heldShift(): Float {
        val row = rowOf(draggingId) ?: return 0f
        return startOffset + dragged - row.offset
    }

    /** Moves the held song past the row under its middle. */
    fun swapIfNeeded() {
        val row = rowOf(draggingId) ?: return
        val middle = startOffset + dragged + row.size / 2f
        val target = state.layoutInfo.visibleItemsInfo.firstOrNull {
            it.key != draggingId && it.key is Long && middle > it.offset && middle < it.offset + it.size
        } ?: return
        val from = items.indexOfFirst { it.id == draggingId }
        val to = items.indexOfFirst { it.id == target.key }
        if (from < 0 || to < 0) return
        items.add(to, items.removeAt(from))
    }

    // songs loved or unloved here (until the queue comes again from the PC)
    val lovedNow = androidx.compose.runtime.remember { androidx.compose.runtime.mutableStateMapOf<String, Boolean>() }
    LazyColumn(
        Modifier
            .fillMaxSize()
            .pointerInput(Unit) {
                awaitEachGesture {
                    val down = awaitFirstDown(requireUnconsumed = false, pass = PointerEventPass.Initial)
                    val x = down.position.x
                    if (x < size.width - handleFrom || x > size.width - handleTo) return@awaitEachGesture
                    val row = state.layoutInfo.visibleItemsInfo.firstOrNull {
                        it.key is Long && down.position.y >= it.offset && down.position.y < it.offset + it.size
                    } ?: return@awaitEachGesture
                    down.consume()
                    draggingId = row.key as Long
                    startPos = items.indexOfFirst { it.id == draggingId }
                    startOffset = row.offset
                    dragged = 0f
                    try {
                        while (true) {
                            val event = awaitPointerEvent(PointerEventPass.Initial)
                            val change = event.changes.firstOrNull { it.id == down.id } ?: break
                            if (!change.pressed) {
                                change.consume()
                                break
                            }
                            dragged += change.position.y - change.previousPosition.y
                            change.consume()
                            swapIfNeeded()
                            // near the top or bottom: the list scrolls
                            val y = change.position.y
                            val step = when {
                                y < edge -> -(edge - y) / 4f
                                y > size.height - edge -> (y - (size.height - edge)) / 4f
                                else -> 0f
                            }
                            if (step != 0f) scope.launch {
                                state.scrollBy(step)
                                swapIfNeeded()
                            }
                        }
                    } finally {
                        val end = items.indexOfFirst { it.id == draggingId }
                        if (startPos >= 0 && end >= 0 && end != startPos) vm.moveInQueue(q.offset + startPos, q.offset + end)
                        draggingId = null
                        dragged = 0f
                    }
                }
            },
        state = state,
    ) {
        itemsIndexed(items, key = { _, it -> it.id }) { pos, item ->
            val held = item.id == draggingId
            val t = item.track
            // taken: it lifts (a little larger) on a light, see-through white
            val lift by androidx.compose.animation.core.animateFloatAsState(if (held) 1f else 0f, androidx.compose.animation.core.tween(180), label = "lift")
            Box(
                Modifier
                    .zIndex(if (held) 1f else 0f)
                    .graphicsLayer {
                        translationY = if (held) heldShift() else 0f
                        scaleX = 1f + lift * 0.03f
                        scaleY = 1f + lift * 0.03f
                        shadowElevation = lift * 18f
                    }
                    .background(androidx.compose.ui.graphics.Color.White.copy(alpha = 0.14f * lift), RoundedCornerShape(corner(10.dp)))
            ) {
                ListRow(
                    title = t.title,
                    subtitle = listOf(t.artist, t.album).filter { it.isNotBlank() }.joinToString(" · "),
                    picture = com.htpcplayer.remote.ui.coverPicture(vm, t.coverUrl, vm.prefs.queueCovers),
                    marked = item.index == q.current,
                    actions = trackActions(vm, t) + MenuAction(removeText, Icons.Rounded.RemoveCircleOutline) {
                        vm.removeFromQueue(q.offset + items.indexOfFirst { it.id == item.id })
                    },
                    handle = {
                        // the heart: always there (loved: in the accent); a tap loves or unloves the song
                        val loved = lovedNow[t.url] ?: t.favorite
                        Icon(
                            if (loved) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder,
                            stringResource(if (loved) R.string.unfavorite else R.string.favorite),
                            tint = if (loved) accent else Pal.Dim,
                            modifier = Modifier
                                .size(40.dp)
                                .clickable {
                                    lovedNow[t.url] = !loved
                                    vm.favoriteTrack(t, !loved)
                                }
                                .padding(10.dp),
                        )
                        Icon(
                            Icons.Rounded.DragHandle,
                            stringResource(R.string.drag_to_move),
                            tint = if (held) accent else Pal.Dim,
                            modifier = Modifier.size(44.dp).padding(10.dp),
                        )
                    },
                ) { vm.jumpTo(q.offset + pos) }
            }
        }
        if (q.hasMore) item { Text(stringResource(R.string.queue_more), color = Pal.Dim, fontSize = 13.sp, modifier = Modifier.padding(18.dp)) }
    }
}

/** The PC's playlists. */
@Composable
fun PlaylistsScreen(vm: RemoteViewModel) {
    val lists by vm.playlists.collectAsStateWithLifecycle()
    LaunchedEffect(Unit) { vm.loadPlaylists() }
    PageFrame(
        stringResource(R.string.playlists),
        vm,
        actions = { IconButton(onClick = { vm.loadPlaylists() }) { Icon(Icons.Rounded.Refresh, stringResource(R.string.refresh), tint = Pal.Secondary) } },
    ) {
        val l = lists
        when {
            l == null -> EmptyNote(stringResource(R.string.loading))
            l.isEmpty() -> EmptyNote(stringResource(R.string.no_playlists))
            else -> LazyColumn(Modifier.fillMaxSize()) {
                items(l, key = { it.url }) { p ->
                    ListRow(
                        title = p.name,
                        subtitle = "",
                        picture = { Icon(Icons.AutoMirrored.Rounded.PlaylistPlay, null, tint = Pal.Secondary, modifier = Modifier.fillMaxSize().padding(10.dp)) },
                    ) { vm.go(Page.PlaylistPage(p.url, p.name)) }
                }
            }
        }
    }
}

/** A playlist's songs: Play · Shuffle · Download (with a .m3u8 file for the music player on the phone). */
@Composable
fun PlaylistScreen(vm: RemoteViewModel, page: Page.PlaylistPage) {
    val all by vm.playlistTracks.collectAsStateWithLifecycle()
    val playingNow by vm.playingUrl.collectAsStateWithLifecycle()
    LaunchedEffect(page.url) { vm.loadPlaylist(page.url) }
    val tracks = all[page.url]?.map { vm.known(it) }
    PageFrame(page.name, vm) {
        when {
            tracks == null -> EmptyNote(stringResource(R.string.loading))
            tracks.isEmpty() -> EmptyNote(stringResource(R.string.playlist_empty))
            else -> LazyColumn(Modifier.fillMaxSize()) {
                item(key = "head") {
                    Row(
                        Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 8.dp),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        PageButton(Icons.Rounded.PlayArrow, stringResource(R.string.play)) { playFrom(vm, tracks, 0) }
                        PageButton(Icons.Rounded.Shuffle, stringResource(R.string.shuffle)) { vm.enqueue(tracks.take(2000), "shuffle") }
                        PageButton(Icons.Rounded.Download, stringResource(R.string.download)) { vm.download(page.name, tracks, playlistName = page.name) }
                    }
                    Text(
                        stringResource(R.string.n_songs, tracks.size),
                        color = Pal.Dim,
                        fontSize = 13.sp,
                        modifier = Modifier.padding(horizontal = 18.dp),
                    )
                    Spacer(Modifier.height(6.dp))
                }
                itemsIndexed(tracks) { i, t ->
                    ListRow(
                        title = t.title,
                        subtitle = listOf(t.artist, t.album).filter { it.isNotBlank() }.joinToString(" · "),
                        picture = songPicture(vm, t.coverUrl),
                        marked = t.url == playingNow,
                        actions = trackActions(vm, t),
                    ) { playFrom(vm, tracks, i) }
                }
            }
        }
    }
}

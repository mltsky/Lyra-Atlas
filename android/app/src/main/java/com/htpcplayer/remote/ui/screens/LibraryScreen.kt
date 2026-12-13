package com.htpcplayer.remote.ui.screens

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.Subtitles
import androidx.compose.material3.CircularProgressIndicator
import com.htpcplayer.remote.ui.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.platform.LocalContext
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.animation.togetherWith
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.ui.fadeTop
import com.htpcplayer.remote.ui.songPicture
import com.htpcplayer.remote.ui.corner
import com.htpcplayer.remote.data.Album
import com.htpcplayer.remote.data.ArtistGroup
import com.htpcplayer.remote.ui.ActionsMenu
import com.htpcplayer.remote.ui.Cover
import com.htpcplayer.remote.ui.EmptyNote
import com.htpcplayer.remote.ui.ListRow
import com.htpcplayer.remote.ui.LocalAccent
import com.htpcplayer.remote.ui.Page
import com.htpcplayer.remote.ui.PageFrame
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteViewModel
import com.htpcplayer.remote.ui.TabStrip
import com.htpcplayer.remote.ui.categoryColor

/** The mini player's library: the categories, then Artists · Albums · Songs, and the search (music or lyrics). */
@Composable
fun LibraryScreen(vm: RemoteViewModel) {
    val library by vm.library.collectAsStateWithLifecycle()
    val progress by vm.libraryProgress.collectAsStateWithLifecycle()
    val playingNow by vm.playingUrl.collectAsStateWithLifecycle()
    val lyricResults by vm.lyricResults.collectAsStateWithLifecycle()
    val lyricSearching by vm.lyricSearching.collectAsStateWithLifecycle()
    val changes by vm.prefs.changes.collectAsStateWithLifecycle()
    val accent = LocalAccent.current
    val colored = changes >= 0 && vm.prefs.categoryColors

    PageFrame(
        stringResource(R.string.library),
        vm,
        actions = {
            if (progress != null) {
                CircularProgressIndicator(Modifier.padding(14.dp).size(20.dp), color = accent, strokeWidth = 2.dp)
            } else {
                IconButton(onClick = { vm.refreshLibrary(force = true) }) { Icon(Icons.Rounded.Refresh, stringResource(R.string.refresh), tint = Pal.Secondary) }
            }
        },
    ) {
        val index = library
        if (index == null) {
            val p = progress
            EmptyNote(
                if (p != null && p.second > 0) stringResource(R.string.library_reading, p.first, p.second)
                else stringResource(R.string.library_loading)
            )
            return@PageFrame
        }

        // ---- categories (Modern · Classical · Soundtracks)
        val categories = index.categories
        // the tabs (then the categories) side by side in one row: the list follows the finger, and the next one comes in
        // with it; the tab strip and the category follow once it settles. A tap on a tab slides there too.
        val pageCount = categories.size * 3
        val pageOf = { c: String, t: Int -> categories.indexOf(c).coerceAtLeast(0) * 3 + t.coerceIn(0, 2) }
        val pager = androidx.compose.foundation.pager.rememberPagerState(initialPage = pageOf(vm.category, vm.tab)) { pageCount }
        LaunchedEffect(pager) {
            androidx.compose.runtime.snapshotFlow { pager.settledPage }.collect { page ->
                val c = categories.getOrNull(page / 3) ?: return@collect
                if (vm.category != c) vm.category = c
                if (vm.tab != page % 3) vm.tab = page % 3
            }
        }
        val wanted = pageOf(vm.category, vm.tab)
        LaunchedEffect(wanted) {
            if (wanted != pager.settledPage && !pager.isScrollInProgress) {
                // (a neighbour slides in; a page further away is jumped to: sliding past the pages between drew each
                // of them, their long lists and covers, and the switch was slow)
                if (vm.prefs.animations && kotlin.math.abs(wanted - pager.settledPage) == 1) pager.animateScrollToPage(wanted, animationSpec = androidx.compose.animation.core.tween(260))
                else pager.scrollToPage(wanted)
            }
        }
        // where the pages are while a finger moves them (read while drawing the tabs' marks)
        val pagePos = { pager.currentPage + pager.currentPageOffsetFraction }
        val tabPos = { (pagePos() - 3 * categories.indexOf(vm.category).coerceAtLeast(0)).coerceIn(0f, 2f) }
        val categoryPos = {
            val g = pagePos().coerceAtLeast(0f)
            val k = kotlin.math.floor(g / 3f)
            val within = g - 3f * k
            if (within > 2f) k + (within - 2f) else k
        }

        if (categories.size > 1) {
            TabStrip(
                categories.map { categoryName(it) },
                categories.indexOf(vm.category).coerceAtLeast(0),
                categories.map { if (vm.prefs.categoryTabColors) categoryColor(it) else accent },
                { vm.category = categories[it] },
                fontSize = 15,
                compact = true,
                position = categoryPos,
            )
        }

        // ---- search
        SearchBox(vm)

        // back (the phone's back gesture, from the screen's edge): the menu, sliding in from the left
        if (vm.prefs.librarySwipe) androidx.activity.compose.BackHandler { vm.toMenu() }
        Column(Modifier.weight(1f).fillMaxWidth()) {

        val cat = index.category(vm.category)
        val playingUrl = playingNow

        if (vm.lyricMode && vm.query.isNotBlank()) {
            // Search lyrics: the songs with the words, and the line
            LaunchedEffect(vm.query, vm.lyricMode) { vm.searchLyrics(vm.query) }
            val results = lyricResults
            when {
                results == null || (lyricSearching && results.isEmpty()) -> EmptyNote(stringResource(R.string.lyrics_searching))
                results.isEmpty() -> EmptyNote(stringResource(R.string.no_results))
                else -> LazyColumn(Modifier.fillMaxSize().fadeTop()) {
                    itemsIndexed(results, key = { _, r -> r.first.url }) { i, (t, line) ->
                        ListRow(
                            title = t.title,
                            subtitle = "“$line”",
                            picture = songPicture(vm, t.coverUrl),
                            marked = t.url == playingUrl,
                            actions = trackActions(vm, t),
                        ) { playFrom(vm, results.map { it.first }, i) }
                    }
                }
            }
            return@PageFrame
        }

        // ---- Artists · Albums · Songs
        val first = when (vm.category) {
            "classical" -> stringResource(R.string.composers)
            "soundtracks" -> stringResource(R.string.franchises)
            else -> stringResource(R.string.artists)
        }
        val classical = vm.category == "classical"
        TabStrip(
            listOf(first, stringResource(R.string.albums), stringResource(if (classical) (if (vm.prefs.classicalPeriods) R.string.periods else R.string.works) else R.string.songs)),
            vm.tab,
            listOf(accent),
            { vm.tab = it },
            position = tabPos,
        )
        Spacer(Modifier.height(4.dp))

        Box(Modifier.weight(1f).fillMaxWidth()) {
        androidx.compose.foundation.pager.HorizontalPager(
            state = pager,
            userScrollEnabled = vm.prefs.librarySwipe,
            modifier = Modifier.fillMaxSize(),
            key = { it },
            beyondViewportPageCount = 1,   // (the tabs beside it are ready: a swipe or tap shows them at once)
        ) { page ->
        val shownCategory = categories.getOrElse(page / 3) { categories.first() }
        val shownTab = page % 3
        val shownCat = index.category(shownCategory)
        Column(Modifier.fillMaxSize()) {
            val (artists, albums, tracks) = remember(shownCat, vm.query) { shownCat.search(vm.query) }
            when (shownTab) {
                0 -> if (artists.isEmpty()) EmptyNote(stringResource(R.string.no_results)) else LazyColumn(Modifier.fillMaxSize().fadeTop()) {
                    items(artists, key = { "a:" + it.name }) { g ->
                        ListRow(
                            title = g.name,
                            titleExtra = romanOf(g),
                            subtitle = albumsCount(g, LocalContext.current),
                            picture = { ArtistPicture(vm, g, shownCategory, Modifier.fillMaxSize()) },
                            actions = artistActions(vm, g),
                        ) { vm.go(Page.Artist(shownCategory, g.name)) }
                    }
                }
                1 -> if (albums.isEmpty()) EmptyNote(stringResource(R.string.no_results)) else AlbumList(vm, albums, playingUrl)
                // classical: the works (each opens with its recordings and movements)
                else -> if (shownCategory == "classical" && vm.prefs.classicalPeriods) {
                    // the periods (by the composers' years, from the PC), each with its composers
                    val periodOf = remember(shownCat) {
                        shownCat.tracks.filter { it.period.isNotBlank() }.associate { it.composer.trim().lowercase() to it.period }
                    }
                    val grouped = remember(shownCat, vm.query) {
                        artists.groupBy { periodOf[it.name.trim().lowercase()] ?: "" }
                            .toList().sortedBy { (p, _) -> if (p.isBlank()) "\uFFFF" else p }
                    }
                    if (grouped.isEmpty()) EmptyNote(stringResource(R.string.no_results)) else LazyColumn(Modifier.fillMaxSize().fadeTop()) {
                        grouped.forEach { (period, list) ->
                            item(key = "p:$period") {
                                Text(
                                    period.ifBlank { stringResource(R.string.period_unknown) },
                                    color = accent, fontWeight = androidx.compose.ui.text.font.FontWeight.SemiBold,
                                    modifier = Modifier.padding(start = 16.dp, top = 14.dp, bottom = 4.dp),
                                )
                            }
                            items(list, key = { "pa:" + period + ":" + it.name }) { g ->
                                ListRow(
                                    title = g.name,
                                    titleExtra = romanOf(g),
                                    subtitle = albumsCount(g, LocalContext.current),
                                    picture = { ArtistPicture(vm, g, shownCategory, Modifier.fillMaxSize()) },
                                    actions = artistActions(vm, g),
                                ) { vm.go(Page.Artist(shownCategory, g.name)) }
                            }
                        }
                    }
                } else if (shownCategory == "classical") {
                    val works = remember(shownCat, vm.query) { shownCat.searchWorks(vm.query) }
                    if (works.isEmpty()) EmptyNote(stringResource(R.string.no_results)) else AlbumList(vm, works, playingUrl, covers = false)
                } else if (tracks.isEmpty()) EmptyNote(stringResource(R.string.no_results)) else LazyColumn(Modifier.fillMaxSize().fadeTop()) {
                    itemsIndexed(tracks, key = { _, t -> t.url }) { i, t ->
                        ListRow(
                            title = t.title,
                            subtitle = listOf(t.artist, t.album).filter { it.isNotBlank() }.joinToString(" · "),
                            picture = songPicture(vm, t.coverUrl),
                            marked = t.url == playingUrl,
                            actions = trackActions(vm, t),
                            trailing = t.length.ifBlank { null },
                            loved = t.favorite,
                        ) { playFrom(vm, tracks, i) }
                    }
                }
            }
        }
        }
        // from the left edge: the menu (a swipe that starts there isn't the list's)
        if (vm.prefs.librarySwipe) {
            val density = androidx.compose.ui.platform.LocalDensity.current
            val swipeAt = with(density) { 72.dp.toPx() }
            Box(
                Modifier
                    .align(Alignment.CenterStart)
                    .width(22.dp)
                    .fillMaxHeight()
                    .pointerInput(Unit) {
                        var moved = 0f
                        detectHorizontalDragGestures(
                            onDragStart = { moved = 0f },
                            onDragEnd = { if (moved > swipeAt) vm.toMenu() },
                        ) { change, amount ->
                            moved += amount
                            change.consume()
                        }
                    },
            )
        }
        }
        }
    }
}

/**
 * A sideways swipe in the library: the next (or previous) tab; past the last tab, the next category's first tab (past the
 * first, the previous category's last).
 */
private fun stepLibrary(vm: RemoteViewModel, categories: List<String>, by: Int) {
    val tabs = 3
    val next = vm.tab + by
    if (next in 0 until tabs) {
        vm.tab = next
        return
    }
    val at = categories.indexOf(vm.category)
    val other = at + by
    if (at < 0 || other !in categories.indices) return
    vm.category = categories[other]
    vm.tab = if (by > 0) 0 else tabs - 1
}

@Composable
fun categoryName(c: String): String = stringResource(
    when (c) {
        "classical" -> R.string.cat_classical
        "soundtracks" -> R.string.cat_soundtracks
        else -> R.string.cat_modern
    }
)

/** The artist's name in Latin letters (sent by the PC), or "" when it is already in them. */
private fun romanOf(g: ArtistGroup): String {
    val songs = g.albums.asSequence().flatMap { it.tracks.asSequence() }
    return songs.firstOrNull { it.albumArtist == g.name && it.albumArtistRoman.isNotBlank() }?.albumArtistRoman
        ?: songs.firstOrNull { it.artist == g.name && it.artistRoman.isNotBlank() }?.artistRoman
        ?: ""
}

/** "1 album · 12 songs" / "3 albums · 40 songs" (a plain function: the screen passes its context). */
private fun albumsCount(g: ArtistGroup, context: android.content.Context): String =
    if (g.albums.size == 1) context.getString(R.string.one_album_songs, g.trackCount)
    else context.getString(R.string.albums_songs, g.albums.size, g.trackCount)

/** The search line: what is typed, and the switch between searching music and searching lyrics. */
@Composable
private fun SearchBox(vm: RemoteViewModel) {
    val accent = LocalAccent.current
    Row(
        Modifier
            .fillMaxWidth()
            .padding(horizontal = 14.dp, vertical = 8.dp)
            // translucent white, or no box at all (Settings › Library)
            .background(
                if (vm.prefs.searchStyle == "transparent") androidx.compose.ui.graphics.Color.Transparent else androidx.compose.ui.graphics.Color.White.copy(alpha = 0.13f),
                RoundedCornerShape(corner(10.dp)),
            )
            .padding(start = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(Icons.Rounded.Search, null, tint = Pal.Secondary)
        Box(Modifier.weight(1f).padding(horizontal = 10.dp)) {
            if (vm.query.isEmpty()) {
                Text(
                    stringResource(if (vm.lyricMode) R.string.search_lyrics_hint else R.string.search_hint),
                    color = Pal.Dim,
                    fontSize = 15.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            BasicTextField(
                value = vm.query,
                onValueChange = { vm.query = it },
                singleLine = true,
                textStyle = TextStyle(color = Pal.Text, fontSize = 15.sp),
                cursorBrush = SolidColor(accent),
                modifier = Modifier.fillMaxWidth(),
            )
        }
        if (vm.query.isNotEmpty()) {
            IconButton(onClick = { vm.query = "" }) { Icon(Icons.Rounded.Close, stringResource(R.string.clear), tint = Pal.Dim) }
        }
        if (vm.canSearchLyrics) {
            // the switch: ♪ music ↔ lyrics (its color says which)
            IconButton(onClick = { vm.lyricMode = !vm.lyricMode }) {
                Icon(
                    if (vm.lyricMode) Icons.Rounded.Subtitles else Icons.Rounded.MusicNote,
                    stringResource(if (vm.lyricMode) R.string.search_music else R.string.search_lyrics),
                    tint = if (vm.lyricMode) accent else Pal.Secondary,
                )
            }
        }
    }
}

/** The albums: a grid of covers (or a list, in the settings). */
@Composable
fun AlbumList(vm: RemoteViewModel, albums: List<Album>, playingUrl: String?, showArtist: Boolean = true, covers: Boolean = true) {
    // a list (the grid off, or the works: names only, a work has no cover of its own)
    if (!vm.prefs.albumGrid || !covers) {
        LazyColumn(Modifier.fillMaxSize().fadeTop()) {
            items(albums, key = { it.key }) { a ->
                ListRow(
                    title = a.title,
                    subtitle = listOf(if (showArtist) a.artist else "", if (vm.prefs.albumKind) a.kind else a.year).filter { it.isNotBlank() }.joinToString(" · "),
                    picture = com.htpcplayer.remote.ui.coverPicture(vm, a.coverTrack, covers),
                    marked = playingUrl != null && a.tracks.any { it.url == playingUrl },
                    actions = albumActions(vm, a, showArtist),
                ) { vm.go(Page.Album(a.category, a.key)) }
            }
        }
        return
    }
    LazyVerticalGrid(
        columns = GridCells.Adaptive(gridCell(vm)),
        contentPadding = PaddingValues(12.dp),
        modifier = Modifier.fillMaxSize().fadeTop(),
    ) {
        items(albums, key = { it.key }) { a -> AlbumCell(vm, a, playingUrl != null && a.tracks.any { it.url == playingUrl }, showArtist) }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
fun AlbumCell(vm: RemoteViewModel, a: Album, playing: Boolean, showArtist: Boolean) {
    var open by remember { mutableStateOf(false) }
    val accent = LocalAccent.current
    Box(Modifier.padding(6.dp)) {
        Column(
            Modifier.combinedClickable(onClick = { vm.go(Page.Album(a.category, a.key)) }, onLongClick = { open = true })
        ) {
            Box {
                Cover(vm.artUrl(a.coverTrack), Modifier.fillMaxWidth().aspectRatio(1f))
                if (playing) {
                    // the selection mark: the album with the song playing
                    Box(Modifier.align(Alignment.BottomStart).fillMaxWidth().height(3.dp).background(accent))
                }
            }
            // the text under the cover, as set in Settings › Library
            val p = vm.prefs
            val scale = when (p.gridTextSize) {
                "small" -> 0.86f
                "large" -> 1.15f
                else -> 1f
            }
            Text(
                a.title,
                color = if (playing) accent else Pal.Text,
                fontSize = (14 * scale).sp,
                fontWeight = if (p.gridTitleBold) FontWeight.SemiBold else FontWeight.Normal,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.padding(top = 6.dp),
            )
            val sub = listOf(if (showArtist && p.gridShowArtist) a.artist else "", if (p.albumKind) a.kind else if (p.gridShowYear) a.year else "").filter { it.isNotBlank() }.joinToString(" · ")
            if (sub.isNotEmpty()) Text(sub, color = Pal.Dim, fontSize = (12 * scale).sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        ActionsMenu(open, { open = false }, albumActions(vm, a, showArtist))
    }
}


/** The albums' grid: the smallest width of a cover (Settings › Library). */
fun gridCell(vm: RemoteViewModel): androidx.compose.ui.unit.Dp = when (vm.prefs.gridSize) {
    "small" -> 108.dp
    "large" -> 200.dp
    else -> 150.dp
}

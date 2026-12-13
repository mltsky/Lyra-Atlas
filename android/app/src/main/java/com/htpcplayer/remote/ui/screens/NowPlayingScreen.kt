package com.htpcplayer.remote.ui.screens

import android.os.SystemClock
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.VolumeOff
import androidx.compose.material.icons.automirrored.rounded.VolumeUp
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.FavoriteBorder
import androidx.compose.material.icons.rounded.HeartBroken
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Repeat
import androidx.compose.material.icons.rounded.RepeatOne
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material.icons.rounded.Star
import androidx.compose.material.icons.rounded.StarBorder
import androidx.compose.material.icons.rounded.Subtitles
import com.htpcplayer.remote.ui.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.ui.corner
import com.htpcplayer.remote.data.CategoryIndex
import com.htpcplayer.remote.data.LyricsDoc
import com.htpcplayer.remote.data.Track
import com.htpcplayer.remote.ui.ActionsMenu
import com.htpcplayer.remote.ui.Cover
import com.htpcplayer.remote.ui.EmptyNote
import com.htpcplayer.remote.ui.LocalAccent
import com.htpcplayer.remote.ui.Page
import com.htpcplayer.remote.ui.PageFrame
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteViewModel
import com.htpcplayer.remote.ui.ThinBar
import com.htpcplayer.remote.ui.formatTime
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

/**
 * The mini player's "Now playing": the cover (a tap: the lyrics in its place, as on the PC; a long press: the lyrics page),
 * the song, the thin bar with its dot, the six round buttons, the volume, the line sung, and "Up next".
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
fun NowPlayingScreen(vm: RemoteViewModel) {
    val s by vm.player.collectAsStateWithLifecycle()
    val library by vm.library.collectAsStateWithLifecycle()
    val doc by vm.lyrics.collectAsStateWithLifecycle()
    val upNext by vm.upNext.collectAsStateWithLifecycle()
    val previous by vm.previous.collectAsStateWithLifecycle()
    val accent = LocalAccent.current
    val p = vm.prefs
    val context = androidx.compose.ui.platform.LocalContext.current

    // the clock that moves the bar between the PC's updates
    var now by remember { mutableLongStateOf(SystemClock.elapsedRealtime()) }
    LaunchedEffect(s.playing) {
        while (true) {
            now = SystemClock.elapsedRealtime()
            delay(if (s.playing) 200 else 1000)
        }
    }

    val t = s.track
    val known = t?.let { library?.byUrl?.get(it.url) }
    var options by remember { mutableStateOf(false) }
    var info by remember { mutableStateOf(false) }
    var lyricsInCover by remember { mutableStateOf(false) }

    PageFrame(
        stringResource(R.string.now_playing),
        vm,
        actions = {
            if (p.npLyricsButton) {
                IconButton(onClick = { vm.go(Page.Lyrics) }) { Icon(Icons.Rounded.Subtitles, stringResource(R.string.lyrics), tint = Pal.Secondary) }
            }
            if (known != null) {
                Box {
                    IconButton(onClick = { options = true }) { Icon(Icons.Rounded.MoreVert, stringResource(R.string.more), tint = Pal.Secondary) }
                    ActionsMenu(options, { options = false }, trackActions(vm, known, playing = true))
                }
            }
        },
    ) {
        if (t == null) {
            EmptyNote(stringResource(if (s.connected) R.string.nothing_playing else R.string.err_player_not_connected))
            return@PageFrame
        }
        // read only where it is shown (the bar, the time, the lines), so the rest of the page isn't drawn again every tick
        val position = { s.positionAt(now) }
        val left = p.npAlign == "left"
        val textAlign = if (left) TextAlign.Start else TextAlign.Center
        val d = doc
        val showSnippet = p.lyricSnippet && !lyricsInCover && d != null && d.synced && d.lines.isNotEmpty()
        val n = upNext

        // everything fits the screen: the cover takes what the rest leaves
        BoxWithConstraints(Modifier.fillMaxSize().padding(horizontal = 24.dp)) {
            // the room below the cover depends on the settings only, never on whether there are lyrics or a next song,
            // so nothing moves up or down as they come and go
            val below = 252.dp + (if (p.lyricSnippet) 52.dp else 0.dp) + (if (p.showUpNext) 76.dp else 0.dp)
            val coverSide = (maxHeight - below).coerceIn(120.dp, minOf(maxWidth * 0.9f, 460.dp))
            Column(Modifier.fillMaxSize(), horizontalAlignment = Alignment.CenterHorizontally) {
                Spacer(Modifier.weight(0.5f))

                // ---- the covers: the one playing, with the one before at its left and the next at its right, all
                // following the finger; let go past a third and the next (or previous) slides into place
                val currentCover = known?.coverUrl ?: t.url
                val lyricsLook = lyricsStyle(vm)
                CoverCarousel(
                    vm = vm,
                    side = coverSide,
                    current = currentCover,
                    trackKey = t.url,
                    previous = previous?.coverUrl,
                    next = n?.coverUrl,
                    swipe = p.swipeToSkip,
                    sides = p.npCoverSides,
                    // (a video playing on the PC: a tap plays it here too, in step with the PC)
                    onTap = { if (s.isVideo) vm.watchInStep(context) else lyricsInCover = !lyricsInCover },
                    onLongTap = { vm.go(Page.Lyrics) },
                    onDoubleTap = if (p.heartDoubleTap) ({ vm.toggleFavorite() }) else null,
                    favorite = t.favorite,
                ) {
                    val lyricsAlpha by animateFloatAsState(if (lyricsInCover) 1f else 0f, tween(250), label = "coverLyrics")
                    if (lyricsAlpha > 0.01f) {
                        Box(
                            Modifier
                                .fillMaxSize()
                                .graphicsLayer { alpha = lyricsAlpha }
                                .background(Color.Black.copy(alpha = 0.69f))
                        ) {
                            CoverLyrics(doc, position, lyricsLook)
                        }
                    }
                }
                Spacer(Modifier.height(14.dp))

                // ---- the song
                Column(Modifier.fillMaxWidth(), horizontalAlignment = if (left) Alignment.Start else Alignment.CenterHorizontally) {
                    Text(
                        t.title,
                        color = Pal.Text,
                        fontSize = 21.sp,
                        fontWeight = FontWeight.SemiBold,
                        fontFamily = com.htpcplayer.remote.ui.LocalTitleFont.current,
                        textAlign = textAlign,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Text(
                        t.artist,
                        color = Pal.Secondary,
                        fontSize = 15.sp,
                        textAlign = textAlign,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable(enabled = known != null) {
                                if (known != null) vm.go(Page.Artist(known.category, known.shownAlbumArtist))
                            },
                    )
                    // the album and the year, or the year alone (a tap: the song's details)
                    val line = if (p.npYearOnly) t.year else listOf(t.album, t.year).filter { it.isNotBlank() }.joinToString("  ·  ")
                    if (line.isNotEmpty()) {
                        Text(
                            line,
                            color = Pal.Dim,
                            fontSize = 13.sp,
                            textAlign = textAlign,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable {
                                    if (p.npYearOnly) info = true
                                    else if (known != null) vm.go(Page.Album(known.category, CategoryIndex.albumKey(known)))
                                },
                        )
                    }
                }

                // ---- the bar
                Spacer(Modifier.height(8.dp))
                ProgressBlock(vm, position, s.durationMs, accent)

                // ---- the buttons: play in the middle, previous and next beside it, shuffle and repeat at the ends
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.CenterVertically) {
                    RoundButton(Icons.Rounded.Shuffle, stringResource(R.string.shuffle), if (s.shuffle) accent else Pal.Dim, 44.dp, 23.dp) {
                        vm.command("/api/shuffle", "value" to !s.shuffle)
                    }
                    RoundButton(Icons.Rounded.SkipPrevious, stringResource(R.string.previous), Pal.Text, 54.dp, 32.dp) { vm.command("/api/prev") }
                    RoundButton(
                        if (s.playing) Icons.Rounded.Pause else Icons.Rounded.PlayArrow,
                        stringResource(if (s.playing) R.string.pause else R.string.play),
                        Pal.Text, 68.dp, 46.dp,
                    ) { vm.playPause() }
                    RoundButton(Icons.Rounded.SkipNext, stringResource(R.string.next), Pal.Text, 54.dp, 32.dp) { vm.command("/api/next") }
                    RoundButton(
                        if (s.repeat == "one") Icons.Rounded.RepeatOne else Icons.Rounded.Repeat,
                        stringResource(R.string.repeat),
                        if (s.repeat == "none") Pal.Dim else accent, 44.dp, 23.dp,
                    ) { vm.command("/api/repeat", "value" to "cycle") }
                }

                // ---- the favorite, and the rating beside it
                Row(Modifier.height(34.dp), horizontalArrangement = Arrangement.Center, verticalAlignment = Alignment.CenterVertically) {
                    // with "two taps on the cover" the heart hides: the cover is where it is given
                    if (!p.heartDoubleTap) Icon(
                        if (t.favorite) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder,
                        stringResource(R.string.favorite),
                        tint = if (t.favorite) accent else Pal.Secondary,
                        modifier = Modifier
                            .size(34.dp)
                            .clip(CircleShape)
                            .clickable { vm.toggleFavorite() }
                            .padding(5.dp),
                    )
                    if (p.npRating) {
                        if (!p.heartDoubleTap) Spacer(Modifier.width(8.dp))
                        val stars = t.rating.roundToInt()
                        for (i in 1..5) {
                            Icon(
                                if (i <= stars) Icons.Rounded.Star else Icons.Rounded.StarBorder,
                                null,
                                tint = if (i <= stars) accent else Pal.Dim.copy(alpha = 0.7f),
                                modifier = Modifier
                                    .size(24.dp)
                                    .clip(CircleShape)
                                    .clickable { vm.rate(if (stars == i) 0.0 else i.toDouble()) }
                                    .padding(5.dp),
                            )
                        }
                    }
                }

                // ---- volume
                var volumeDrag by remember { mutableStateOf<Float?>(null) }
                Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.fillMaxWidth().padding(horizontal = 14.dp)) {
                    Icon(
                        if (s.muted) Icons.AutoMirrored.Rounded.VolumeOff else Icons.AutoMirrored.Rounded.VolumeUp,
                        stringResource(R.string.mute),
                        tint = if (s.muted) Pal.Danger else Pal.Secondary,
                        modifier = Modifier
                            .size(32.dp)
                            .clip(CircleShape)
                            .clickable { vm.command("/api/mute", "value" to !s.muted) }
                            .padding(5.dp),
                    )
                    Spacer(Modifier.width(8.dp))
                    ThinBar(
                        fraction = s.volume / 100f,
                        color = accent,
                        height = 4.dp,
                        dot = false,
                        modifier = Modifier.weight(1f),
                        onChange = { volumeDrag = it },
                        onDone = {
                            volumeDrag = null
                            vm.setVolume((it * 100).roundToInt())
                        },
                    )
                    Text(
                        "${volumeDrag?.let { (it * 100).roundToInt() } ?: s.volume}",
                        color = Pal.Secondary,
                        fontSize = 12.5.sp,
                        textAlign = TextAlign.End,
                        modifier = Modifier.width(38.dp),
                    )
                }

                // ---- the line sung, and the next one
                if (p.lyricSnippet) Box(Modifier.fillMaxWidth().height(52.dp)) {
                if (showSnippet && d != null) Snippet(d, position, lyricsStyle(vm))
                }

                // ---- up next
                if (p.showUpNext) Box(Modifier.fillMaxWidth().height(76.dp), contentAlignment = Alignment.BottomCenter) {
                    if (n != null) UpNext(vm, n, accent) { vm.command("/api/next") }
                }
                Spacer(Modifier.weight(0.5f))
            }
        }
    }

    if (info && t != null) SongInfo(vm, t, known) { info = false }
}

/**
 * The covers side by side: the one playing in the middle, the one before at its left and the next at its right. A finger
 * moves all three; let go past a third of the width and the neighbor slides into place (the song changes on the PC), else
 * they spring back. The new song's cover is the one already in place, so nothing jumps.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun CoverCarousel(
    vm: RemoteViewModel,
    side: androidx.compose.ui.unit.Dp,
    current: String,
    trackKey: String,
    previous: String?,
    next: String?,
    swipe: Boolean,
    sides: Boolean,
    onTap: () -> Unit,
    onLongTap: () -> Unit,
    onDoubleTap: (() -> Unit)? = null,
    favorite: Boolean = false,
    overlay: @Composable () -> Unit,
) {
    // the heart that pops on the cover after two taps
    val pop = remember { Animatable(0f) }
    var popLoved by remember { mutableStateOf(true) }   // the heart that pops: full (loved) or broken (unloved)
    val slide = remember { Animatable(0f) }
    val scope = rememberCoroutineScope()
    val density = androidx.compose.ui.platform.LocalDensity.current
    val gap = with(density) { 18.dp.toPx() }
    val width = with(density) { side.toPx() }
    val step = width + gap
    // the song playing, read by the swipe's coroutine (it waits for it to change)
    val song by androidx.compose.runtime.rememberUpdatedState(trackKey)
    var swiping by remember { mutableStateOf(false) }
    // the song changed by itself (a button, the PC): the covers back in the middle
    LaunchedEffect(trackKey) { if (!swiping) slide.snapTo(0f) }

    /** Let go past a third: the cover goes, the song changes on the PC, the new cover comes in. */
    suspend fun skip(toPrevious: Boolean) {
        swiping = true
        val before = song
        slide.animateTo(if (toPrevious) step else -step, tween(200))
        // a swipe back goes to the previous song itself, even in the middle of this one (the button restarts it first)
        if (toPrevious) vm.command("/api/prev", "direct" to true) else vm.command("/api/next")
        if (sides) {
            // the neighbor is in the middle now; when the song changes it becomes the cover playing (the same picture)
            kotlinx.coroutines.withTimeoutOrNull(2500) { androidx.compose.runtime.snapshotFlow { song }.first { it != before } }
            if (song != before) slide.snapTo(0f) else slide.animateTo(0f, spring(dampingRatio = 0.8f, stiffness = 400f))
        } else {
            // waits off the other side for the new song, then slides in with its cover (already loaded, see below)
            slide.snapTo(if (toPrevious) -step else step)
            kotlinx.coroutines.withTimeoutOrNull(2500) { androidx.compose.runtime.snapshotFlow { song }.first { it != before } }
            slide.animateTo(0f, spring(dampingRatio = 0.85f, stiffness = 380f))
        }
        swiping = false
    }

    Box(
        Modifier
            .fillMaxWidth()
            .height(side)
            .pointerInput(swipe, step) {
                if (!swipe) return@pointerInput
                detectHorizontalDragGestures(
                    onDragEnd = {
                        scope.launch {
                            val v = slide.value
                            val toPrevious = v > 0
                            val target = if (toPrevious) previous else next
                            if (kotlin.math.abs(v) > width / 3f && (target != null || !sides)) {
                                skip(toPrevious)
                            } else {
                                slide.animateTo(0f, spring(dampingRatio = 0.7f, stiffness = 500f))
                            }
                        }
                    },
                    onDragCancel = { scope.launch { slide.animateTo(0f) } },
                ) { change, amount ->
                    change.consume()
                    // past the last song (or the first) it gives less
                    val resist = if (sides && ((slide.value > 0 && previous == null) || (slide.value < 0 && next == null))) 0.3f else 1f
                    scope.launch { slide.snapTo(slide.value + amount * resist) }
                }
            },
        contentAlignment = Alignment.Center,
    ) {
        @Composable
        fun Card(url: String?, offset: () -> Float, content: @Composable () -> Unit = {}) {
            Box(
                Modifier
                    .size(side)
                    .graphicsLayer {
                        // (read while drawing: a finger moving the covers doesn't compose the page again)
                        val offset = offset()
                        translationX = offset
                        val away = (kotlin.math.abs(offset) / step).coerceIn(0f, 1f)
                        alpha = 1f - away * 0.45f
                        scaleX = 1f - away * 0.06f
                        scaleY = 1f - away * 0.06f
                    },
            ) {
                Cover(if (!url.isNullOrEmpty()) vm.artUrl(url, big = true) else null, Modifier.fillMaxSize(), corner = 16.dp)
                content()
            }
        }
        // the neighbors: shown at the sides, or hidden but loaded (so the new cover is there at once)
        if (previous != null) Card(previous, { if (sides) slide.value - step else 100000f })
        if (next != null) Card(next, { if (sides) slide.value + step else 100000f })
        Box(
            Modifier
                .size(side)
                .graphicsLayer { translationX = slide.value }
                .clip(RoundedCornerShape(corner(16.dp)))
                .combinedClickable(
                    onClick = onTap,
                    onLongClick = onLongTap,
                    onDoubleClick = onDoubleTap?.let { act ->
                        {
                            popLoved = !favorite
                            act()
                            scope.launch {
                                pop.snapTo(0.01f)
                                pop.animateTo(1f, tween(380))
                                pop.snapTo(0f)
                            }
                        }
                    },
                ),
        ) {
            Cover(vm.artUrl(current, big = true), Modifier.fillMaxSize(), corner = 16.dp)
            overlay()
            if (pop.value > 0f) {
                val v = pop.value
                Icon(
                    if (popLoved) Icons.Rounded.Favorite else Icons.Rounded.HeartBroken,
                    null,
                    tint = Color.White,
                    modifier = Modifier
                        .align(Alignment.Center)
                        .size(side * 0.3f)
                        .graphicsLayer {
                            // loved: it grows in with a bounce; unloved: the broken heart shrinks and drops away
                            val grow = if (popLoved) {
                                if (v < 0.35f) 0.6f + v / 0.35f * 0.5f else 1.1f - (v - 0.35f) * 0.15f
                            } else {
                                1f - v * 0.35f
                            }
                            if (!popLoved) translationY = v * size.height * 0.25f
                            scaleX = grow
                            scaleY = grow
                            alpha = if (v < 0.6f) 0.92f else 0.92f * (1f - (v - 0.6f) / 0.4f)
                        },
                )
            }
        }
    }
}

/** The song's details in a window (with "only the year" under the artist): album, year, genre, track, rating, where. */
@Composable
private fun SongInfo(vm: RemoteViewModel, t: com.htpcplayer.remote.data.NowTrack, known: Track?, close: () -> Unit) {
    val accent = LocalAccent.current
    androidx.compose.material3.AlertDialog(
        onDismissRequest = close,
        title = { Text(t.title, fontFamily = com.htpcplayer.remote.ui.LocalTitleFont.current) },
        text = {
            Column {
                @Composable
                fun Row2(label: Int, value: String) {
                    if (value.isBlank()) return
                    Row(Modifier.padding(vertical = 3.dp)) {
                        Text(stringResource(label), color = Pal.Dim, fontSize = 14.sp, modifier = Modifier.width(96.dp))
                        Text(value, color = Pal.Text, fontSize = 14.sp)
                    }
                }
                Row2(R.string.info_artist, t.artist)
                Row2(R.string.album, t.album)
                Row2(R.string.info_album_artist, known?.albumArtist ?: t.albumArtist)
                Row2(R.string.info_year, t.year)
                Row2(R.string.info_genre, known?.genre ?: "")
                Row2(R.string.info_track, known?.let { k -> if (k.track > 0) (if (k.disc > 0) "${k.disc}." else "") + k.track else "" } ?: "")
                Row2(R.string.info_composer, known?.composer ?: "")
                Row2(R.string.info_work, known?.work ?: "")
                Row2(if (known?.sectionNoun == "act") R.string.info_act else R.string.info_part, known?.section ?: "")
                Row2(R.string.info_period, known?.period ?: "")
                Row2(R.string.info_franchise, known?.let { k -> k.franchise.ifBlank { k.soundtrackFor } } ?: "")
                Row2(R.string.info_length, known?.length ?: "")
                Row2(R.string.info_file, known?.fileName ?: "")
            }
        },
        confirmButton = {
            if (known != null) {
                androidx.compose.material3.TextButton(onClick = {
                    close()
                    vm.go(Page.Album(known.category, CategoryIndex.albumKey(known)))
                }) { Text(stringResource(R.string.go_to_album), color = accent) }
            }
        },
        dismissButton = { androidx.compose.material3.TextButton(onClick = close) { Text(stringResource(R.string.close), color = Pal.Secondary) } },
        containerColor = Pal.Panel,
        titleContentColor = Pal.Text,
        textContentColor = Pal.Secondary,
        shape = RoundedCornerShape(corner(14.dp)),
    )
}

/** A round button that pops when pressed (as the mini player's). */
@Composable
private fun RoundButton(icon: ImageVector, label: String, tint: Color, box: Dp, size: Dp, fill: Color = Color.Transparent, onClick: () -> Unit) {
    val scale = remember { Animatable(1f) }
    val scope = rememberCoroutineScope()
    Box(
        Modifier
            .size(box)
            .scale(scale.value)
            .clip(CircleShape)
            .background(fill)
            .clickable {
                scope.launch {
                    scale.animateTo(0.86f, tween(70))
                    scale.animateTo(1f, tween(140))
                }
                onClick()
            },
        contentAlignment = Alignment.Center,
    ) {
        Icon(icon, label, tint = tint, modifier = Modifier.size(size))
    }
}

/** The lyrics where the cover was: the line sung in the middle, two before and two after. */
@Composable
private fun CoverLyrics(doc: LyricsDoc?, position: () -> Long, style: LyricsStyle) {
    val atState = remember(doc) { androidx.compose.runtime.derivedStateOf { doc?.indexAt(position()) ?: -1 } }
    val accent = style.highlight
    Box(Modifier.fillMaxSize().padding(18.dp), contentAlignment = Alignment.Center) {
        when {
            doc == null -> Text(stringResource(R.string.loading), color = Pal.Dim, fontSize = 15.sp)
            !doc.found || doc.lines.isEmpty() -> Text(stringResource(R.string.no_lyrics), color = Pal.Dim, fontSize = 15.sp)
            !doc.synced -> Text(
                doc.lines.take(14).joinToString("\n") { it.text },
                color = Pal.Secondary,
                fontSize = 14.sp,
                textAlign = TextAlign.Center,
            )
            else -> {
                val at = atState.value
                Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    for (i in (at - 2)..(at + 2)) {
                        val line = doc.lines.getOrNull(i) ?: continue
                        val on = i == at
                        Text(
                            line.text.ifBlank { "♪" },
                            style = androidx.compose.ui.text.TextStyle(
                                color = if (on) accent else Pal.Secondary.copy(alpha = if (kotlin.math.abs(i - at) == 1) 0.75f else 0.45f),
                                fontSize = if (on) 19.sp else 15.sp,
                                fontWeight = if (on) FontWeight.Bold else FontWeight.Normal,
                                fontFamily = style.font,
                                textAlign = TextAlign.Center,
                                // the line sung slanted when italic is on (the same everywhere the lyrics show)
                                textGeometricTransform = if (style.italic && on) androidx.compose.ui.text.style.TextGeometricTransform(skewX = -0.22f) else null,
                            ),
                        )
                    }
                }
            }
        }
    }
}

/** The mini player's "Up next" card: the next song's cover, the label, its title and artist. */
@Composable
private fun UpNext(vm: RemoteViewModel, t: Track, accent: Color, onClick: () -> Unit) {
    Row(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(corner(12.dp)))
            .background(accent.copy(alpha = 0.16f))
            .clickable(onClick = onClick)
            .padding(start = 12.dp, end = 14.dp, top = 9.dp, bottom = 9.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Cover(vm.artUrl(t.coverUrl), Modifier.size(46.dp), corner = 8.dp)
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(stringResource(R.string.up_next).uppercase(), color = com.htpcplayer.remote.ui.LocalDecor.current, fontSize = 11.sp, fontWeight = FontWeight.SemiBold, letterSpacing = 1.sp)
            Text(t.title, color = Pal.Text, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 2.dp))
            Text(
                listOf(t.artist, t.album).filter { it.isNotBlank() }.joinToString("  ·  "),
                color = Pal.Secondary,
                fontSize = 12.5.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

/** The bar and the time: the only part of the page that changes with every tick of the clock. */
@Composable
private fun ProgressBlock(vm: RemoteViewModel, position: () -> Long, durationMs: Long, accent: Color) {
    var seeking by remember { mutableStateOf<Float?>(null) }
    val duration = durationMs.coerceAtLeast(1)
    val now = position()
    ThinBar(
        fraction = now.toFloat() / duration,
        color = accent,
        modifier = Modifier.fillMaxWidth().padding(horizontal = 4.dp),
        onChange = { seeking = it },
        onDone = {
            seeking = null
            vm.seek((it * duration).toLong())
        },
    )
    Text(
        formatTime(seeking?.let { (it * duration).toLong() } ?: now) + " / " + formatTime(durationMs),
        color = Pal.Dim,
        fontSize = 12.sp,
        textAlign = TextAlign.End,
        modifier = Modifier.fillMaxWidth().padding(end = 6.dp),
    )
}

/** The line sung and the next one (drawn again only when the line changes). */
@Composable
private fun Snippet(d: LyricsDoc, position: () -> Long, look: LyricsStyle) {
    val atState = remember(d) { androidx.compose.runtime.derivedStateOf { d.indexAt(position()) } }
    val at = atState.value
    val sung = d.lines.getOrNull(at)?.text.orEmpty()
    val next = d.lines.getOrNull(at + 1)?.text.orEmpty()
    Column(Modifier.fillMaxWidth().padding(top = 6.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        // (the whole width: the old line and the new one stay centered while they cross)
        Crossfade(targetState = sung, animationSpec = tween(300), label = "line", modifier = Modifier.fillMaxWidth()) { text ->
            Text(
                text.ifBlank { "♪" },
                style = androidx.compose.ui.text.TextStyle(
                    color = Pal.Text,
                    fontSize = 16.sp,
                    fontWeight = FontWeight.SemiBold,
                    fontFamily = look.font,
                    textAlign = TextAlign.Center,
                    textGeometricTransform = if (look.italic) androidx.compose.ui.text.style.TextGeometricTransform(skewX = -0.22f) else null,
                ),
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.fillMaxWidth(),
            )
        }
        if (next.isNotBlank()) Text(next, color = Pal.Dim, fontSize = 13.sp, fontFamily = look.font, textAlign = TextAlign.Center, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.fillMaxWidth().padding(top = 2.dp))
    }
}

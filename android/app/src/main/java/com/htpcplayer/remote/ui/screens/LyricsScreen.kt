package com.htpcplayer.remote.ui.screens

import android.os.SystemClock
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.DragInteraction
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material.icons.rounded.ZoomOut
import androidx.compose.material.icons.rounded.ZoomIn
import com.htpcplayer.remote.ui.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.ui.corner
import com.htpcplayer.remote.ui.EmptyNote
import com.htpcplayer.remote.ui.LocalAccent
import com.htpcplayer.remote.ui.PageFrame
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteViewModel
import com.htpcplayer.remote.ui.categoryColor
import kotlinx.coroutines.delay

/**
 * The lyrics, on a page of their own: synced ones follow the song (the line sung in the accent, in the middle), a tap on a
 * line goes there; plain ones scroll. The cover dim behind, the screen kept on, the text size at the top.
 */
@Composable
fun LyricsScreen(vm: RemoteViewModel) {
    val s by vm.player.collectAsStateWithLifecycle()
    val doc by vm.lyrics.collectAsStateWithLifecycle()
    val library by vm.library.collectAsStateWithLifecycle()
    val changes by vm.prefs.changes.collectAsStateWithLifecycle()
    val t = s.track
    val known = t?.let { library?.byUrl?.get(it.url) }
    val accent = if (changes >= 0 && vm.prefs.categoryColors && known != null) categoryColor(known.category) else Pal.Modern
    val size = vm.prefs.lyricsSize

    val view = LocalView.current
    DisposableEffect(changes) {
        view.keepScreenOn = vm.prefs.keepScreenOn
        onDispose { view.keepScreenOn = false }
    }

    var now by remember { mutableLongStateOf(SystemClock.elapsedRealtime()) }
    LaunchedEffect(s.playing) {
        while (true) {
            now = SystemClock.elapsedRealtime()
            delay(if (s.playing) 100 else 500)
        }
    }

    var editing by remember { mutableStateOf(false) }
    var saving by remember { mutableStateOf(false) }

    CompositionLocalProvider(LocalAccent provides accent) {
        if (editing && t != null) LyricsEditor(
            start = doc?.takeIf { it.found }?.toText() ?: "",
            position = { s.positionAt(SystemClock.elapsedRealtime()) },
            playPause = { vm.playPause() },
            saving = saving,
            onSave = { text ->
                saving = true
                vm.saveLyrics(text) { ok ->
                    saving = false
                    if (ok) editing = false
                }
            },
            onClose = { editing = false },
        )
        Box(Modifier.fillMaxSize()) {
            PageFrame(
                stringResource(R.string.lyrics),
                vm,
                fadeBottom = false,   // (the list fades at its own edges)
                actions = {
                    // edit them (and save them on the PC)
                    if (vm.canEditLyrics && t != null) IconButton(onClick = { editing = true }) {
                        Icon(Icons.Rounded.Edit, stringResource(R.string.lyrics_edit), tint = Pal.Secondary)
                    }
                    IconButton(onClick = { vm.prefs.lyricsSize = (size - 2f).coerceAtLeast(16f) }) {
                        Icon(Icons.Rounded.ZoomOut, stringResource(R.string.smaller), tint = Pal.Secondary)
                    }
                    IconButton(onClick = { vm.prefs.lyricsSize = (size + 2f).coerceAtMost(48f) }) {
                        Icon(Icons.Rounded.ZoomIn, stringResource(R.string.larger), tint = Pal.Secondary)
                    }
                },
            ) {
                if (t == null) {
                    EmptyNote(stringResource(R.string.nothing_playing))
                    return@PageFrame
                }
                // the song, small and centered (the title a little bolder), as on the PC's Lyrics page
                androidx.compose.foundation.layout.Column(
                    Modifier.fillMaxWidth().padding(horizontal = 24.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Text(
                        t.title,
                        color = Pal.Text,
                        fontSize = 14.sp,
                        fontWeight = FontWeight.SemiBold,
                        fontFamily = com.htpcplayer.remote.ui.LocalTitleFont.current,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        textAlign = TextAlign.Center,
                    )
                    if (t.artist.isNotBlank()) Text(
                        t.artist,
                        color = Pal.Dim,
                        fontSize = 12.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        textAlign = TextAlign.Center,
                    )
                }
                Box(Modifier.weight(1f)) {
                    val d = doc
                    when {
                        d == null -> EmptyNote(stringResource(R.string.loading))
                        !d.found || d.lines.isEmpty() -> EmptyNote(stringResource(R.string.no_lyrics))
                        d.synced -> SyncedLyrics(vm, d, { s.positionAt(now) }, size, lyricsStyle(vm), three = vm.prefs.lyricsThreeLines)
                        else -> PlainLyrics(d, size, lyricsStyle(vm))
                    }
                }
            }
        }
    }
}

/** How the lyrics look (Settings › Lyrics). */
data class LyricsStyle(
    val highlight: Color,
    val italic: Boolean,
    val fade: Boolean,
    val center: Boolean,
    val glow: Boolean,
    val grow: Boolean,
    val font: androidx.compose.ui.text.font.FontFamily = androidx.compose.ui.text.font.FontFamily.Default,
)

@Composable
fun lyricsStyle(vm: RemoteViewModel): LyricsStyle {
    val changes by vm.prefs.changes.collectAsStateWithLifecycle()
    val colors by vm.albumColors.collectAsStateWithLifecycle()
    val accent = LocalAccent.current
    val p = vm.prefs
    if (changes < 0) return LyricsStyle(accent, false, true, false, true, true)
    val highlight = when (p.lyricsHighlight) {
        "album" -> colors?.vivid ?: accent
        "white" -> Pal.Text
        else -> accent
    }
    val font = remember(p.lyricsFont) { com.htpcplayer.remote.ui.fontFamilyOf(p.lyricsFont) }
    return LyricsStyle(highlight, p.lyricsItalic, p.lyricsFade, p.lyricsAlign == "center", p.lyricsGlow, p.lyricsGrow, font)
}

/** The list fades out at its top and bottom edges. */
private fun Modifier.fadeEdges(on: Boolean): Modifier = if (!on) this else this
    .graphicsLayer(compositingStrategy = CompositingStrategy.Offscreen)
    .drawWithContent {
        drawContent()
        drawRect(
            Brush.verticalGradient(0f to Color.Transparent, 0.14f to Color.Black, 0.82f to Color.Black, 1f to Color.Transparent),
            blendMode = BlendMode.DstIn,
        )
    }

@Composable
private fun SyncedLyrics(vm: RemoteViewModel, d: com.htpcplayer.remote.data.LyricsDoc, position: () -> Long, size: Float, style: LyricsStyle, three: Boolean = false) {
    val accent = style.highlight
    val state = rememberLazyListState()
    // only a new line sung draws the list again (not every tick of the clock)
    val currentState = remember(d) { androidx.compose.runtime.derivedStateOf { d.indexAt(position()) } }
    val current = currentState.value
    var following by remember(d.url) { mutableStateOf(true) }

    // a finger on the list stops following; "Follow" (or a tap on a line) starts again
    LaunchedEffect(state) {
        state.interactionSource.interactions.collect { if (it is DragInteraction.Start) following = false }
    }
    // the line sung in the middle of the whole screen (not of the list, which starts under the title bar)
    var listTop by remember { androidx.compose.runtime.mutableFloatStateOf(0f) }
    val screenHeight = LocalView.current.rootView.height.toFloat()
    LaunchedEffect(current, following) {
        if (!following || current < 0) return@LaunchedEffect
        val info = state.layoutInfo
        val seen = info.visibleItemsInfo
        val itemSize = (seen.firstOrNull { it.index == current }?.size ?: seen.map { it.size }.average().takeIf { !it.isNaN() }?.toInt() ?: 0).toFloat()
        val viewport = info.viewportSize.height.toFloat()
        val middle = (screenHeight / 2f - listTop).coerceIn(itemSize / 2f, (viewport - itemSize / 2f).coerceAtLeast(itemSize / 2f))
        state.animateScrollToItem(current, scrollOffset = (info.beforeContentPadding - middle + itemSize / 2f).toInt())
    }

    Box(Modifier.fillMaxSize().onGloballyPositioned { listTop = it.positionInRoot().y }) {
        LazyColumn(
            state = state,
            contentPadding = PaddingValues(top = 80.dp, bottom = 280.dp),
            modifier = Modifier.fillMaxSize().fadeEdges(style.fade && !three),
            userScrollEnabled = !three,
        ) {
            itemsIndexed(d.lines) { i, line ->
                val on = i == current
                val distance = if (current < 0) i + 1 else kotlin.math.abs(i - current)
                val color by animateColorAsState(
                    when {
                        on -> accent
                        i < current -> Pal.Secondary.copy(alpha = 0.75f)
                        else -> Pal.Secondary
                    },
                    tween(350),
                    label = "line",
                )
                val alpha by animateFloatAsState(
                    when {
                        // only three lines: the others fade out as the list slides to the next line
                        three && distance > 1 -> 0f
                        !style.fade || on -> 1f
                        else -> (1f - distance * 0.16f).coerceAtLeast(0.22f)
                    },
                    tween(350),
                    label = "fade",
                )
                val grow by animateFloatAsState(if (style.grow && on) 1.07f else 1f, tween(300), label = "grow")
                Text(
                    line.text.ifBlank { "♪" },
                    style = TextStyle(
                        color = color,
                        fontSize = size.sp,
                        lineHeight = (size * 1.25f).sp,
                        fontWeight = if (on) FontWeight.Bold else FontWeight.Medium,
                        // italic drawn slanted (the same on every line, whatever the font has)
                        textGeometricTransform = if (style.italic && on) androidx.compose.ui.text.style.TextGeometricTransform(skewX = -0.22f) else null,
                        fontFamily = style.font,
                        textAlign = if (style.center) TextAlign.Center else TextAlign.Start,
                        shadow = if (style.glow && on) Shadow(accent.copy(alpha = 0.75f), blurRadius = size * 0.9f) else null,
                    ),
                    modifier = Modifier
                        .fillMaxWidth()
                        .graphicsLayer {
                            this.alpha = alpha
                            scaleX = grow
                            scaleY = grow
                            transformOrigin = TransformOrigin(if (style.center) 0.5f else 0f, 0.5f)
                        }
                        .clickable(enabled = line.timeMs >= 0) {
                            following = true
                            vm.seek(line.timeMs)
                        }
                        .padding(horizontal = 22.dp, vertical = 8.dp),
                )
            }
        }
        if (!following) {
            Text(
                stringResource(R.string.follow),
                color = Pal.Text,
                fontSize = 14.sp,
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .padding(bottom = 14.dp)
                    .background(accent.copy(alpha = 0.85f), RoundedCornerShape(corner(6.dp)))
                    .clickable { following = true }
                    .padding(horizontal = 18.dp, vertical = 9.dp),
            )
        }
    }
}

@Composable
private fun PlainLyrics(d: com.htpcplayer.remote.data.LyricsDoc, size: Float, style: LyricsStyle) {
    LazyColumn(contentPadding = PaddingValues(vertical = 40.dp), modifier = Modifier.fillMaxSize().fadeEdges(style.fade)) {
        itemsIndexed(d.lines) { _, line ->
            Text(
                line.text,
                style = TextStyle(
                    color = Pal.Secondary,
                    fontSize = (size * 0.85f).sp,
                    lineHeight = (size * 1.15f).sp,
                    fontFamily = style.font,
                    textAlign = if (style.center) TextAlign.Center else TextAlign.Start,
                ),
                modifier = Modifier.fillMaxWidth().padding(horizontal = 22.dp, vertical = 3.dp),
            )
        }
    }
}

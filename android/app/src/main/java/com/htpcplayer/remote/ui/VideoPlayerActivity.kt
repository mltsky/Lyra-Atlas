@file:androidx.annotation.OptIn(androidx.media3.common.util.UnstableApi::class)

package com.htpcplayer.remote.ui

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.rounded.AspectRatio
import androidx.compose.material.icons.rounded.Audiotrack
import androidx.compose.material.icons.rounded.Forward30
import androidx.compose.material.icons.rounded.HighQuality
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Replay10
import androidx.compose.material.icons.rounded.Subtitles
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.IconButton
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.lifecycleScope
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MimeTypes
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.common.TrackSelectionOverride
import androidx.media3.common.Tracks
import androidx.media3.datasource.DefaultDataSource
import androidx.media3.datasource.DefaultHttpDataSource
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.ui.AspectRatioFrameLayout
import androidx.media3.ui.PlayerView
import com.htpcplayer.remote.LocaleWrap
import com.htpcplayer.remote.R
import com.htpcplayer.remote.RemoteApp
import com.htpcplayer.remote.data.Prefs
import com.htpcplayer.remote.data.StreamServer
import kotlinx.coroutines.Dispatchers
import android.os.SystemClock
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONObject
import java.util.concurrent.TimeUnit

/**
 * A video from the PC's media server, played on the phone, full screen. The file as it is when the phone can play it
 * (seeking, its sound tracks and subtitles, and the subtitle files beside it); converted on the PC while it plays when
 * it can't (its picture or sound — DTS, some HEVC, old AVI...), or always if chosen (to save data away from home): then
 * a seek asks the PC again from there. Where it was left is kept, and it starts there the next time.
 */
class VideoPlayerActivity : ComponentActivity() {
    companion object {
        /** mirror: the video the PC is playing, played here in step with it (from where it is; its pauses and seeks too). */
        fun start(context: Context, server: StreamServer, id: String, title: String, mirror: Boolean = false, startMs: Long = -1) {
            context.startActivity(
                Intent(context, VideoPlayerActivity::class.java)
                    .putExtra("base", server.base).putExtra("auth", server.auth)
                    .putExtra("id", id).putExtra("title", title)
                    .putExtra("mirror", mirror).putExtra("startMs", startMs)
                    .apply { if (context !is android.app.Activity) addFlags(Intent.FLAG_ACTIVITY_NEW_TASK) }
            )
        }
    }

    private class Subtitle(val index: Int, val label: String, val format: String)

    private lateinit var prefs: Prefs
    private lateinit var player: ExoPlayer
    private var base = ""
    private var auth = ""
    private var id = ""

    // what plays: the file, or the converted stream (from offsetMs on)
    private val converted = mutableStateOf(false)
    private var offsetMs = 0L
    private val durationKnown = mutableLongStateOf(0L)   // (from the PC: the converted stream doesn't say)
    private var subtitles: List<Subtitle> = emptyList()
    private val message = mutableStateOf("")
    private val tracksVersion = mutableIntStateOf(0)

    // in step with the PC (the video it plays, mirrored here)
    private val mirror = mutableStateOf(false)
    private lateinit var api: com.htpcplayer.remote.net.Api

    override fun attachBaseContext(newBase: Context) {
        super.attachBaseContext(LocaleWrap.wrap(newBase))
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        prefs = (application as RemoteApp).prefs
        api = (application as RemoteApp).api
        mirror.value = intent.getBooleanExtra("mirror", false)
        base = intent.getStringExtra("base").orEmpty()
        auth = intent.getStringExtra("auth").orEmpty()
        id = intent.getStringExtra("id").orEmpty()
        val title = intent.getStringExtra("title").orEmpty()
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        WindowCompat.getInsetsController(window, window.decorView).apply {
            hide(WindowInsetsCompat.Type.systemBars())
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        }

        // (a converted stream takes a moment to start: longer waits than usual)
        val http = DefaultHttpDataSource.Factory()
            .setConnectTimeoutMs(15_000).setReadTimeoutMs(45_000).setAllowCrossProtocolRedirects(true)
            .setUserAgent("LyraRemote")
        player = ExoPlayer.Builder(this)
            .setMediaSourceFactory(DefaultMediaSourceFactory(DefaultDataSource.Factory(this, http)))
            .build()
        player.addListener(object : Player.Listener {
            override fun onTracksChanged(tracks: Tracks) {
                tracksVersion.intValue++
                // the file's picture or sound can't be played here (DTS, an old codec): converted on the PC instead
                if (converted.value || tracks.groups.isEmpty()) return
                val video = tracks.groups.filter { it.type == C.TRACK_TYPE_VIDEO }
                val audio = tracks.groups.filter { it.type == C.TRACK_TYPE_AUDIO }
                if ((video.isNotEmpty() && video.none { it.isSupported }) || (audio.isNotEmpty() && audio.none { it.isSupported }))
                    convert(position(), getString(R.string.watch_converting_codec))
            }

            override fun onPlayerError(error: PlaybackException) {
                if (!converted.value) convert(position(), getString(R.string.watch_converting_codec))
                else message.value = getString(
                    if (error.errorCode == PlaybackException.ERROR_CODE_IO_BAD_HTTP_STATUS) R.string.watch_busy else R.string.watch_failed
                )
            }
        })

        val resume = if (mirror.value) intent.getLongExtra("startMs", 0L).coerceAtLeast(0) else prefs.videoResume(id)
        lifecycleScope.launch {
            probe()
            if (prefs.videoAlwaysConvert) convert(resume, "") else playFile(resume)
            if (mirror.value) {
                message.value = getString(R.string.watch_mirror_on)
                followPc()
            }
        }
        lifecycleScope.launch {
            // where it was left, kept every few seconds (cleared near the end: watched)
            while (isActive) {
                delay(5000)
                keepPosition()
            }
        }

        setContent {
            RemoteTheme(light = false) {
                PlayerScreen(title)
            }
        }
    }

    // ---------------------------------------------------------------- playing

    private fun url(path: String, params: String = ""): String = "$base$path?$auth" + if (params.isNotEmpty()) "&$params" else ""

    /** Its length and the subtitle files beside it, from the PC. */
    private suspend fun probe() {
        try {
            val o = withContext(Dispatchers.IO) {
                val client = OkHttpClient.Builder().readTimeout(20, TimeUnit.SECONDS).build()
                client.newCall(Request.Builder().url(url("/lyra/v1/videos/$id/probe")).build()).execute().use { r ->
                    if (r.isSuccessful) JSONObject(r.body?.string() ?: "{}") else JSONObject()
                }
            }
            durationKnown.longValue = o.optLong("durationMs", 0L)
            val a = o.optJSONArray("subtitles")
            subtitles = if (a == null) emptyList() else (0 until a.length()).mapNotNull { i ->
                a.optJSONObject(i)?.let { Subtitle(it.optInt("index"), it.optString("label"), it.optString("format")) }
            }
        } catch (_: Exception) {
            // (played without them)
        }
    }

    private fun playFile(startMs: Long) {
        converted.value = false
        offsetMs = 0
        val subs = subtitles.map { s ->
            MediaItem.SubtitleConfiguration.Builder(Uri.parse(url("/lyra/v1/videos/$id/subtitle", "i=${s.index}")))
                .setMimeType(
                    when (s.format) {
                        "vtt" -> MimeTypes.TEXT_VTT
                        "ass", "ssa" -> MimeTypes.TEXT_SSA
                        else -> MimeTypes.APPLICATION_SUBRIP
                    }
                )
                .setLabel(s.label)
                .setLanguage(s.label.split('.').lastOrNull()?.takeIf { it.length in 2..3 })
                .build()
        }
        val item = MediaItem.Builder().setUri(url("/lyra/v1/videos/$id/stream")).setSubtitleConfigurations(subs).build()
        player.setMediaItem(item, startMs.coerceAtLeast(0))
        player.prepare()
        player.play()
    }

    /** Converted on the PC, from startMs on (a seek asks again from there). */
    private fun convert(startMs: Long, why: String) {
        converted.value = true
        offsetMs = startMs.coerceAtLeast(0)
        message.value = why
        val params = "convert=1&start=" + "%.3f".format(java.util.Locale.ROOT, offsetMs / 1000.0) + "&height=${prefs.videoHeight}"
        val item = MediaItem.Builder().setUri(url("/lyra/v1/videos/$id/stream", params)).setMimeType(MimeTypes.VIDEO_MP2T).build()
        player.setMediaItem(item)
        player.prepare()
        player.play()
    }

    /**
     * In step with the PC: every couple of seconds, its position and whether it plays; this follows (a seek when they're
     * more than a moment apart — longer while converted, where a seek asks the PC again). When the PC moves on to
     * something else, this stops following and plays on by itself.
     */
    private var lastFollowSeek = 0L

    private suspend fun followPc() {
        while (lifecycleScope.isActive && mirror.value) {
            try {
                val sent = SystemClock.elapsedRealtime()
                val s = api.state()
                val trip = SystemClock.elapsedRealtime() - sent
                if (!s.isVideo || s.streamId != id) {
                    mirror.value = false
                    message.value = getString(R.string.watch_mirror_ended)
                    break
                }
                if (s.playing && !player.playWhenReady) player.play()
                if (!s.playing && player.playWhenReady) player.pause()
                // (a seek only when this plays, and not again right after one: while converted each seek has the PC
                // convert again from there — seeking every moment it was behind kept it loading, and crashed the server)
                val calm = SystemClock.elapsedRealtime() - lastFollowSeek > (if (converted.value) 20_000 else 6_000)
                if (player.playbackState == Player.STATE_READY && calm) {
                    val target = s.positionMs + if (s.playing) trip / 2 else 0
                    val apart = kotlin.math.abs(position() - target)
                    if (apart > (if (converted.value) 8_000 else 1_200)) {
                        lastFollowSeek = SystemClock.elapsedRealtime()
                        seek(target + if (converted.value && s.playing) 3_000 else 0)
                    }
                }
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (_: Exception) {
                // (the PC didn't answer: asked again in a moment)
            }
            delay(2000)
        }
    }

    /** Played or paused here: in step, the PC too. */
    private fun playPause() {
        val play = !player.isPlaying
        if (play) player.play() else player.pause()
        if (mirror.value) lifecycleScope.launch { runCatching { api.command("/api/playpause") } }
    }

    /** A seek here: in step, the PC's too. */
    private fun seekBoth(ms: Long) {
        seek(ms)
        if (mirror.value) lifecycleScope.launch { runCatching { api.command("/api/seek", mapOf("position" to ms.coerceAtLeast(0))) } }
    }

    fun position(): Long = if (converted.value) offsetMs + player.currentPosition.coerceAtLeast(0) else player.currentPosition.coerceAtLeast(0)

    fun duration(): Long {
        if (durationKnown.longValue > 0) return durationKnown.longValue
        return if (!converted.value && player.duration != C.TIME_UNSET) player.duration else 0L
    }

    fun seek(ms: Long) {
        val to = ms.coerceIn(0, duration().takeIf { it > 0 } ?: Long.MAX_VALUE)
        if (converted.value) convert(to, "") else player.seekTo(to)
        message.value = ""
    }

    private fun keepPosition() {
        if (mirror.value) return   // (the PC keeps its own place)
        val d = duration()
        val p = position()
        when {
            d > 0 && p > d - 3 * 60_000 && p > d * 0.92 -> prefs.setVideoResume(id, 0)   // (watched)
            p > 30_000 -> prefs.setVideoResume(id, p)
        }
    }

    override fun onStop() {
        keepPosition()
        player.pause()
        super.onStop()
    }

    override fun onDestroy() {
        player.release()
        super.onDestroy()
    }

    // ---------------------------------------------------------------- the screen

    @Composable
    private fun PlayerScreen(title: String) {
        val accent = LocalAccent.current
        var controls by remember { mutableStateOf(true) }
        var playing by remember { mutableStateOf(true) }
        var buffering by remember { mutableStateOf(true) }
        var now by remember { mutableLongStateOf(0L) }
        var total by remember { mutableLongStateOf(0L) }
        var dragging by remember { mutableStateOf(false) }
        var dragTo by remember { mutableFloatStateOf(0f) }
        var fill by remember { mutableStateOf(false) }
        var touched by remember { mutableIntStateOf(0) }
        val isConverted by converted
        val note by message

        BackHandler { finish() }
        LaunchedEffect(Unit) {
            while (true) {
                playing = player.isPlaying || player.playWhenReady && player.playbackState == Player.STATE_BUFFERING
                buffering = player.playbackState == Player.STATE_BUFFERING || player.playbackState == Player.STATE_IDLE
                if (!dragging) now = position()
                total = duration()
                delay(250)
            }
        }
        // the controls go after a while (while it plays)
        LaunchedEffect(controls, touched, playing) {
            if (controls && playing) {
                delay(3500)
                controls = false
            }
        }
        LaunchedEffect(note) {
            if (note.isNotEmpty()) {
                delay(6000)
                message.value = ""
            }
        }

        Box(Modifier.fillMaxSize().background(Color.Black)) {
            AndroidView(
                factory = { ctx ->
                    PlayerView(ctx).apply {
                        useController = false
                        player = this@VideoPlayerActivity.player
                        setShowBuffering(PlayerView.SHOW_BUFFERING_NEVER)
                        setKeepContentOnPlayerReset(true)
                    }
                },
                update = { it.resizeMode = if (fill) AspectRatioFrameLayout.RESIZE_MODE_ZOOM else AspectRatioFrameLayout.RESIZE_MODE_FIT },
                modifier = Modifier.fillMaxSize(),
            )
            // a tap shows or hides the controls
            Box(
                Modifier.fillMaxSize().clickable(interactionSource = remember { MutableInteractionSource() }, indication = null) {
                    controls = !controls
                    touched++
                },
            )
            if (buffering) CircularProgressIndicator(Modifier.align(Alignment.Center).size(44.dp), color = accent, strokeWidth = 3.dp)

            AnimatedVisibility(controls, enter = fadeIn(), exit = fadeOut(), modifier = Modifier.fillMaxSize()) {
                Box(Modifier.fillMaxSize().background(Color.Black.copy(alpha = 0.45f))) {
                    // the top: back, the title, the choices
                    Row(
                        Modifier.fillMaxWidth().safeDrawingPadding().padding(horizontal = 4.dp, vertical = 4.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        IconButton(onClick = { finish() }) { Icon(Icons.AutoMirrored.Rounded.ArrowBack, stringResource(R.string.back), tint = Color.White) }
                        Column(Modifier.weight(1f)) {
                            Text(title, color = Color.White, fontSize = 17.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            if (isConverted) Text(stringResource(R.string.watch_converted_badge, prefs.videoHeight), color = accent, fontSize = 12.sp)
                        }
                        TrackMenu(C.TRACK_TYPE_AUDIO, Icons.Rounded.Audiotrack, stringResource(R.string.watch_audio)) { touched++ }
                        TrackMenu(C.TRACK_TYPE_TEXT, Icons.Rounded.Subtitles, stringResource(R.string.watch_subtitles)) { touched++ }
                        QualityMenu { touched++ }
                        IconButton(onClick = { fill = !fill; touched++ }) {
                            Icon(Icons.Rounded.AspectRatio, stringResource(R.string.watch_fill), tint = if (fill) accent else Color.White)
                        }
                    }
                    // the middle: back 10 s, play / pause, ahead 30 s
                    Row(Modifier.align(Alignment.Center), horizontalArrangement = Arrangement.spacedBy(36.dp), verticalAlignment = Alignment.CenterVertically) {
                        IconButton(onClick = { seekBoth(position() - 10_000); touched++ }, Modifier.size(56.dp)) {
                            Icon(Icons.Rounded.Replay10, null, tint = Color.White, modifier = Modifier.size(36.dp))
                        }
                        IconButton(
                            onClick = { playPause(); touched++ },
                            Modifier.size(72.dp).background(Color.White.copy(alpha = 0.14f), RoundedCornerShape(36.dp)),
                        ) {
                            Icon(if (playing) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, null, tint = Color.White, modifier = Modifier.size(46.dp))
                        }
                        IconButton(onClick = { seekBoth(position() + 30_000); touched++ }, Modifier.size(56.dp)) {
                            Icon(Icons.Rounded.Forward30, null, tint = Color.White, modifier = Modifier.size(36.dp))
                        }
                    }
                    // the bottom: where it is
                    Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth().safeDrawingPadding().padding(horizontal = 20.dp, vertical = 8.dp)) {
                        val max = total.coerceAtLeast(1L).toFloat()
                        Slider(
                            value = (if (dragging) dragTo else now.toFloat()).coerceIn(0f, max),
                            onValueChange = { dragging = true; dragTo = it; touched++ },
                            onValueChangeFinished = { seekBoth(dragTo.toLong()); now = dragTo.toLong(); dragging = false },
                            valueRange = 0f..max,
                            enabled = total > 0,
                            colors = SliderDefaults.colors(thumbColor = accent, activeTrackColor = accent, inactiveTrackColor = Color.White.copy(alpha = 0.3f)),
                        )
                        Row {
                            Text(clock(if (dragging) dragTo.toLong() else now), color = Color.White, fontSize = 13.sp)
                            Spacer(Modifier.weight(1f))
                            Text(if (total > 0) clock(total) else "", color = Color.White.copy(alpha = 0.7f), fontSize = 13.sp)
                        }
                    }
                }
            }
            if (note.isNotEmpty()) {
                Text(
                    note, color = Color.White, fontSize = 13.sp,
                    modifier = Modifier.align(Alignment.TopCenter).safeDrawingPadding().padding(top = 64.dp)
                        .background(Color.Black.copy(alpha = 0.7f), RoundedCornerShape(8.dp)).padding(horizontal = 14.dp, vertical = 8.dp),
                )
            }
        }
    }

    /** The sound tracks or subtitles to choose from (the file as it is; a converted one has its first sound only). */
    @Composable
    private fun TrackMenu(type: Int, icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, touched: () -> Unit) {
        val version by tracksVersion
        var open by remember { mutableStateOf(false) }
        val groups = remember(version) { player.currentTracks.groups.filter { it.type == type && it.isSupported } }
        if (converted.value || (type == C.TRACK_TYPE_AUDIO && groups.size < 2) || (type == C.TRACK_TYPE_TEXT && groups.isEmpty())) return
        Box {
            IconButton(onClick = { open = true; touched() }) { Icon(icon, label, tint = Color.White) }
            DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
                if (type == C.TRACK_TYPE_TEXT) {
                    val off = groups.none { it.isSelected }
                    DropdownMenuItem(
                        text = { Text((if (off) "✓  " else "     ") + stringResource(R.string.watch_subtitles_off)) },
                        onClick = {
                            player.trackSelectionParameters = player.trackSelectionParameters.buildUpon().setTrackTypeDisabled(C.TRACK_TYPE_TEXT, true).build()
                            open = false
                        },
                    )
                }
                groups.forEachIndexed { n, g ->
                    val f = g.getTrackFormat(0)
                    val name = listOfNotNull(
                        f.label, f.language?.let { java.util.Locale.forLanguageTag(it).displayLanguage.ifEmpty { it } },
                        f.codecs?.substringBefore('.')?.uppercase(), if (f.channelCount > 0) "${f.channelCount} ch" else null,
                    ).distinct().joinToString(" · ").ifEmpty { "#${n + 1}" }
                    DropdownMenuItem(
                        text = { Text((if (g.isSelected) "✓  " else "     ") + name) },
                        onClick = {
                            player.trackSelectionParameters = player.trackSelectionParameters.buildUpon()
                                .setTrackTypeDisabled(type, false)
                                .setOverrideForType(TrackSelectionOverride(g.mediaTrackGroup, 0))
                                .build()
                            open = false
                        },
                    )
                }
            }
        }
    }

    /** The file as it is, or converted (and at how many lines). */
    @Composable
    private fun QualityMenu(touched: () -> Unit) {
        var open by remember { mutableStateOf(false) }
        Box {
            IconButton(onClick = { open = true; touched() }) { Icon(Icons.Rounded.HighQuality, stringResource(R.string.watch_quality), tint = Color.White) }
            DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
                DropdownMenuItem(
                    text = { Text((if (!converted.value) "✓  " else "     ") + stringResource(R.string.watch_original)) },
                    onClick = {
                        open = false
                        prefs.videoAlwaysConvert = false
                        if (converted.value) playFile(position())
                    },
                )
                for (h in listOf(1080, 720, 480)) {
                    DropdownMenuItem(
                        text = { Text((if (converted.value && prefs.videoHeight == h) "✓  " else "     ") + stringResource(R.string.watch_converted_to, h)) },
                        onClick = {
                            open = false
                            prefs.videoHeight = h
                            prefs.videoAlwaysConvert = true
                            convert(position(), "")
                        },
                    )
                }
            }
        }
    }

    private fun clock(ms: Long): String {
        val s = ms / 1000
        return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, (s / 60) % 60, s % 60) else "%d:%02d".format(s / 60, s % 60)
    }
}

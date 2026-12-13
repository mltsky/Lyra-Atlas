package com.htpcplayer.remote.ui.screens

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.graphics.graphicsLayer
import kotlinx.coroutines.delay
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.QueueMusic
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material.icons.rounded.Subtitles
import androidx.compose.material.icons.rounded.PlayCircle
import androidx.compose.material.icons.automirrored.rounded.PlaylistPlay
import androidx.compose.material.icons.automirrored.rounded.ExitToApp
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.rounded.VideoLibrary
import androidx.compose.material.icons.rounded.Smartphone
import com.htpcplayer.remote.ui.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.download.Downloads
import com.htpcplayer.remote.download.JobStatus
import com.htpcplayer.remote.ui.Cover
import com.htpcplayer.remote.ui.LocalAccent
import com.htpcplayer.remote.ui.LocalCaps
import com.htpcplayer.remote.ui.LocalTitleFont
import com.htpcplayer.remote.ui.Page
import com.htpcplayer.remote.ui.PageFrame
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteViewModel

/** The mini player's menu: what's playing at the top, then the pages in large type. */
@Composable
fun MenuScreen(vm: RemoteViewModel) {
    val nowTrack by vm.nowTrack.collectAsStateWithLifecycle()
    val jobs by Downloads.jobs.collectAsStateWithLifecycle()
    val running = jobs.count { it.status == JobStatus.Running || it.status == JobStatus.Waiting || it.status == JobStatus.Listing }

    val title = when (vm.prefs.menuHeader) {
        "htpc" -> stringResource(R.string.header_htpc)
        "music" -> stringResource(R.string.header_music)
        "name" -> vm.prefs.appName.ifBlank { stringResource(R.string.header_htpc) }
        else -> stringResource(R.string.menu)
    }
    PageFrame(title, vm, showMenu = false, header = vm.prefs.menuHeader != "none", titleBold = vm.prefs.menuHeaderBold) {
        Column(Modifier.weight(1f).verticalScroll(rememberScrollState())) {
            val t = nowTrack
            if (t != null && vm.prefs.menuNowPlaying) {
                Row(
                    Modifier
                        .fillMaxWidth()
                        .clickable { vm.nowPlaying() }
                        .padding(horizontal = 18.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Cover(vm.artUrl(t.url), Modifier.size(52.dp))
                    Spacer(Modifier.width(14.dp))
                    Column(Modifier.weight(1f)) {
                        Text(t.title, color = Pal.Text, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Text(t.artist, color = Pal.Dim, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                }
                Spacer(Modifier.height(6.dp))
            }
            val animate = vm.prefs.animations
            val hidden = vm.prefs.menuHidden
            // ("Watch on the phone": only while the PC's media server is on)
            val server by vm.streamServer.collectAsStateWithLifecycle()
            val shown = vm.prefs.menuOrder.filter { it !in hidden && (it != "watch" || server != null) }
            shown.forEachIndexed { order, item ->
                val label = menuItemName(item) + if (item == "downloads" && running > 0) "  ·  $running" else ""
                val icon = when (item) {
                    "nowplaying" -> Icons.Rounded.PlayCircle
                    "library" -> Icons.Rounded.LibraryMusic
                    "queue" -> Icons.AutoMirrored.Rounded.QueueMusic
                    "playlists" -> Icons.AutoMirrored.Rounded.PlaylistPlay
                    "lyrics" -> Icons.Rounded.Subtitles
                    "videos" -> Icons.Rounded.VideoLibrary
                    "watch" -> Icons.Rounded.Smartphone
                    "downloads" -> Icons.Rounded.Download
                    else -> Icons.Rounded.Settings
                }
                Entry(order, animate, label, if (vm.prefs.menuIcons) icon else null) {
                    when (item) {
                        "nowplaying" -> vm.nowPlaying()
                        "library" -> vm.go(Page.Library)
                        "queue" -> vm.go(Page.Queue)
                        "playlists" -> vm.go(Page.Playlists)
                        "lyrics" -> vm.go(Page.Lyrics)
                        "videos" -> vm.go(Page.Videos)
                        "watch" -> vm.go(Page.PhoneVideos)
                        "downloads" -> vm.go(Page.Downloads)
                        else -> vm.go(Page.Settings)
                    }
                }
            }
            // the last entry: leave the app (the remote stops; the PC keeps playing)
            val activity = androidx.compose.ui.platform.LocalContext.current as? android.app.Activity
            Entry(shown.size, animate, stringResource(R.string.menu_exit), if (vm.prefs.menuIcons) Icons.AutoMirrored.Rounded.ExitToApp else null) {
                activity?.finishAndRemoveTask()
            }
        }
        // the app's name and version, small and centered at the foot of the menu (apart from the title at the top)
        if (vm.prefs.menuFooter) {
            val context = androidx.compose.ui.platform.LocalContext.current
            val version = remember {
                runCatching { context.packageManager.getPackageInfo(context.packageName, 0).versionName }.getOrNull().orEmpty()
            }
            val name = vm.prefs.appName.ifBlank { stringResource(R.string.header_htpc) }
            Text(
                if (version.isNotEmpty()) "$name  ·  $version" else name,
                color = Pal.Dim,
                fontSize = 11.sp,
                letterSpacing = 0.6.sp,
                fontFamily = LocalTitleFont.current,
                textAlign = androidx.compose.ui.text.style.TextAlign.Center,
                modifier = Modifier.fillMaxWidth().padding(top = 6.dp, bottom = 14.dp),
            )
        }
    }
}

/** An entry: it fades and slides in after the one above it (40 ms apart, as on the PC), and slides right while pressed. */
@Composable
private fun Entry(order: Int, animate: Boolean, label: String, icon: ImageVector?, onClick: () -> Unit) {
    val accent = LocalAccent.current
    val appear = remember { Animatable(if (animate) 0f else 1f) }
    LaunchedEffect(Unit) {
        if (!animate) return@LaunchedEffect
        delay(40L * (order + 1))
        appear.animateTo(1f, tween(260))
    }
    val press = remember { MutableInteractionSource() }
    val pressed by press.collectIsPressedAsState()
    val shift by animateDpAsState(if (pressed) 10.dp else 0.dp, tween(170), label = "shift")
    Row(
        Modifier
            .fillMaxWidth()
            .height(60.dp)
            .graphicsLayer {
                alpha = appear.value
                translationY = (1f - appear.value) * 18f
            }
            .background(if (pressed) accent.copy(alpha = 0.12f) else Color.Transparent)
            .clickable(interactionSource = press, indication = null, onClick = onClick),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.width(3.dp).fillMaxHeight().background(if (pressed) accent else Color.Transparent))
        Spacer(Modifier.width(15.dp + shift))
        if (icon != null) {
            Icon(icon, null, tint = com.htpcplayer.remote.ui.LocalDecor.current, modifier = Modifier.size(24.dp))
            Spacer(Modifier.width(18.dp))
        }
        Text(
            if (LocalCaps.current.menu) label.uppercase() else label,
            color = if (pressed) Pal.Text else Pal.Text.copy(alpha = 0.88f),
            fontSize = 22.sp,
            fontFamily = LocalTitleFont.current,
        )
    }
}

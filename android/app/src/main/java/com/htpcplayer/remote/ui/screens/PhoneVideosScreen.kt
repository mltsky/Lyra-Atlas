package com.htpcplayer.remote.ui.screens

import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Replay
import androidx.compose.material.icons.rounded.Smartphone
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.IconButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.data.StreamServer
import com.htpcplayer.remote.data.StreamVideo
import com.htpcplayer.remote.ui.Cover
import com.htpcplayer.remote.ui.EmptyNote
import com.htpcplayer.remote.ui.Icon
import com.htpcplayer.remote.ui.ListRow
import com.htpcplayer.remote.ui.LocalAccent
import com.htpcplayer.remote.ui.MenuAction
import com.htpcplayer.remote.ui.Page
import com.htpcplayer.remote.ui.PageFrame
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteViewModel
import com.htpcplayer.remote.ui.TabStrip

private val phoneTabs = listOf("movies", "shows", "music", "other")

@Composable
private fun phoneTabName(tab: String): String = stringResource(
    when (tab) {
        "movies" -> R.string.videos_tab_movies
        "shows" -> R.string.videos_tab_shows
        "music" -> R.string.videos_tab_music
        else -> R.string.videos_tab_other
    }
)

private fun ordered(list: List<StreamVideo>, tab: String): List<StreamVideo> =
    if (tab == "shows") list.sortedWith(compareBy({ it.season ?: 0 }, { it.episode ?: 0 }, { it.title.lowercase() }))
    else list.sortedWith(compareBy({ it.title.lowercase() }, { it.year ?: 0 }))

/** A line: a group (a show, an artist) or a video. */
private sealed interface PhoneLine {
    data class Group(val name: String, val videos: List<StreamVideo>) : PhoneLine
    data class Item(val video: StreamVideo) : PhoneLine
}

/**
 * The PC's media server's videos, watched on the phone (its own player, full screen): Atlas' films and shows, Lyra's
 * music videos and concerts. Only while the media server plugin is on, on the PC.
 */
@Composable
fun PhoneVideosScreen(vm: RemoteViewModel) {
    val videos by vm.phoneVideos.collectAsStateWithLifecycle()
    val error by vm.phoneVideosError.collectAsStateWithLifecycle()
    val server by vm.streamServer.collectAsStateWithLifecycle()
    val accent = LocalAccent.current
    LaunchedEffect(Unit) { vm.loadPhoneVideos() }
    PhoneFrame(vm, stringResource(R.string.watch)) {
        val all = videos
        if (all == null || server == null) {
            EmptyNote(error.ifEmpty { stringResource(R.string.videos_loading) })
            return@PhoneFrame
        }
        if (all.isEmpty()) {
            EmptyNote(stringResource(R.string.videos_empty))
            return@PhoneFrame
        }
        val tabs = remember(all) { phoneTabs.filter { t -> all.any { it.tab == t } } }
        val current = vm.phoneVideoTab.takeIf { it in tabs } ?: tabs.first()
        if (tabs.size > 1) TabStrip(tabs.map { phoneTabName(it) }, tabs.indexOf(current), tabs.map { accent }, { vm.phoneVideoTab = tabs[it] }, fontSize = 15)
        val lines = remember(all, current) {
            val inTab = all.filter { it.tab == current }
            val groups = inTab.filter { it.group.isNotEmpty() }.groupBy { it.group }.toList().sortedBy { it.first.lowercase() }
                .map { (name, list) -> PhoneLine.Group(name, list) }
            groups + ordered(inTab.filter { it.group.isEmpty() }, current).map { PhoneLine.Item(it) }
        }
        PhoneLines(vm, server!!, lines, current)
    }
}

/** A show's episodes (an artist's videos). */
@Composable
fun PhoneVideoGroupScreen(vm: RemoteViewModel, page: Page.PhoneVideoGroup) {
    val videos by vm.phoneVideos.collectAsStateWithLifecycle()
    val server by vm.streamServer.collectAsStateWithLifecycle()
    PhoneFrame(vm, page.name) {
        val list = remember(videos, page) { ordered(videos.orEmpty().filter { it.tab == page.tab && it.group == page.name }, page.tab) }
        val s = server
        if (list.isEmpty() || s == null) {
            EmptyNote(stringResource(R.string.videos_empty))
            return@PhoneFrame
        }
        PhoneLines(vm, s, list.map { PhoneLine.Item(it) }, page.tab)
    }
}

@Composable
private fun PhoneFrame(vm: RemoteViewModel, title: String, content: @Composable ColumnScope.() -> Unit) {
    val loading by vm.phoneVideosLoading.collectAsStateWithLifecycle()
    val accent = LocalAccent.current
    PageFrame(
        title,
        vm,
        actions = {
            if (loading) CircularProgressIndicator(Modifier.padding(14.dp).size(20.dp), color = accent, strokeWidth = 2.dp)
            else IconButton(onClick = { vm.loadPhoneVideos() }) { Icon(Icons.Rounded.Refresh, stringResource(R.string.refresh), tint = Pal.Secondary) }
        },
        content = content,
    )
}

@Composable
private fun ColumnScope.PhoneLines(vm: RemoteViewModel, server: StreamServer, lines: List<PhoneLine>, tab: String) {
    val context = LocalContext.current
    val fromStart = stringResource(R.string.videos_from_start)
    val watch = stringResource(R.string.watch_here)
    LazyColumn(Modifier.weight(1f), contentPadding = PaddingValues(bottom = 24.dp)) {
        items(lines, key = { if (it is PhoneLine.Group) "g:" + it.name else "v:" + (it as PhoneLine.Item).video.id }) { line ->
            when (line) {
                is PhoneLine.Group -> {
                    val first = line.videos.firstOrNull { it.hasPoster }
                    ListRow(
                        title = line.name,
                        subtitle = stringResource(R.string.videos_count, line.videos.size),
                        picture = { Cover(first?.let { server.poster(it.id, 200) }, Modifier.size(48.dp)) },
                        onClick = { vm.go(Page.PhoneVideoGroup(tab, line.name)) },
                    )
                }
                is PhoneLine.Item -> {
                    val v = line.video
                    val resume = vm.prefs.videoResume(v.id)
                    val details = listOfNotNull(
                        v.year?.toString(),
                        v.runtimeMin?.takeIf { it > 0 }?.let { stringResource(R.string.videos_minutes, it) },
                        if (resume > 0) stringResource(R.string.videos_in_progress) else if (v.watched) "✓" else null,
                    ).joinToString("  ·  ")
                    ListRow(
                        title = v.label,
                        subtitle = details,
                        picture = { Cover(if (v.hasPoster) server.poster(v.id, 200) else null, Modifier.size(48.dp)) },
                        actions = buildList {
                            add(MenuAction(watch, Icons.Rounded.Smartphone) { vm.watchOnPhone(context, v.id, v.label) })
                            if (resume > 0) add(MenuAction(fromStart, Icons.Rounded.Replay) {
                                vm.prefs.setVideoResume(v.id, 0)
                                vm.watchOnPhone(context, v.id, v.label)
                            })
                        },
                        onClick = { vm.watchOnPhone(context, v.id, v.label) },
                    )
                }
            }
        }
    }
}

package com.htpcplayer.remote.ui.screens

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Replay
import androidx.compose.material.icons.rounded.Smartphone
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.IconButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.data.VideoEntry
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

/** The tabs, in this order (only those with videos are shown). */
private val videoTabs = listOf("music", "live", "dvd", "movies", "shows", "other")

@Composable
private fun videoTabName(tab: String): String = stringResource(
    when (tab) {
        "music" -> R.string.videos_tab_music
        "live" -> R.string.videos_tab_live
        "dvd" -> R.string.videos_tab_dvd
        "movies" -> R.string.videos_tab_movies
        "shows" -> R.string.videos_tab_shows
        else -> R.string.videos_tab_other
    }
)

/** One line of a list: a group (an artist, a show), a set (videos joined into one entry), or a video. */
private sealed interface VideoLine {
    data class Group(val name: String, val videos: List<VideoEntry>) : VideoLine
    data class Set(val name: String, val videos: List<VideoEntry>) : VideoLine
    data class Item(val video: VideoEntry) : VideoLine
}

/** Whether a tab lists its groups first (music: by artist; shows: by show). Films are listed as they are. */
private fun grouped(tab: String) = tab != "movies"

private fun orderFor(tab: String): Comparator<VideoEntry> =
    if (tab == "shows") compareBy<VideoEntry>({ it.season ?: 0 }, { it.episode ?: 0 }, { it.title.lowercase() })
    else compareBy<VideoEntry>({ it.year ?: Int.MAX_VALUE }, { it.title.lowercase() })

/** Videos as lines: the ones of one set joined into one line (where the first of them would be). */
private fun withSets(list: List<VideoEntry>, tab: String): List<VideoLine> {
    val sorted = list.sortedWith(orderFor(tab))
    val sets = sorted.filter { it.set != null }.groupBy { it.set!! }
    val done = mutableSetOf<String>()
    val out = mutableListOf<VideoLine>()
    for (v in sorted) {
        val set = v.set
        if (set == null) out += VideoLine.Item(v)
        else if (done.add(set)) {
            val members = sets[set].orEmpty()
            out += if (members.size > 1) VideoLine.Set(set, members) else VideoLine.Item(v)
        }
    }
    return out
}

/** A tab's first level: its artists (or shows), then the videos with none; or (films) the videos. */
private fun tabLines(list: List<VideoEntry>, tab: String): List<VideoLine> {
    if (!grouped(tab)) return withSets(list, tab)
    val groups = list.filter { it.group.isNotEmpty() }.groupBy { it.group }
        .toList().sortedBy { it.first.lowercase() }
        .map { (name, videos) -> VideoLine.Group(name, videos) }
    return groups + withSets(list.filter { it.group.isEmpty() }, tab)
}

/** The PC's video library: tabs for the kinds (music videos, live shows, DVDs, films, shows), each by artist (or show). */
@Composable
fun VideosScreen(vm: RemoteViewModel) {
    val videos by vm.videos.collectAsStateWithLifecycle()
    val error by vm.videosError.collectAsStateWithLifecycle()
    val playingUrl by vm.playingUrl.collectAsStateWithLifecycle()
    val accent = LocalAccent.current

    LaunchedEffect(Unit) { vm.loadVideos() }

    VideosFrame(vm, stringResource(R.string.videos)) {
        val all = videos
        if (all == null) {
            EmptyNote(error.ifEmpty { stringResource(R.string.videos_loading) })
            return@VideosFrame
        }
        if (all.isEmpty()) {
            EmptyNote(stringResource(R.string.videos_empty))
            return@VideosFrame
        }
        val tabs = remember(all) { videoTabs.filter { t -> all.any { it.tab == t } } }
        val current = vm.videoTab.takeIf { it in tabs } ?: tabs.first()
        if (tabs.size > 1) {
            TabStrip(
                tabs.map { videoTabName(it) },
                tabs.indexOf(current),
                tabs.map { accent },
                { vm.videoTab = tabs[it] },
                fontSize = 15,
                compact = tabs.size > 4,
            )
        }
        val lines = remember(all, current) { tabLines(all.filter { it.tab == current }, current) }
        VideoLines(vm, lines, current, "", playingUrl)
    }
}

/** An artist's (or a show's) videos: its sets joined into one entry each. */
@Composable
fun VideoGroupScreen(vm: RemoteViewModel, page: Page.VideoGroup) {
    val videos by vm.videos.collectAsStateWithLifecycle()
    val playingUrl by vm.playingUrl.collectAsStateWithLifecycle()
    VideosFrame(vm, page.name) {
        val list = remember(videos, page) { videos.orEmpty().filter { it.tab == page.tab && it.group == page.name } }
        if (list.isEmpty()) {
            EmptyNote(stringResource(R.string.videos_empty))
            return@VideosFrame
        }
        val lines = remember(list) { withSets(list, page.tab) }
        VideoLines(vm, lines, page.tab, page.name, playingUrl)
    }
}

/** The videos of one set (the discs of one DVD...): pick which one to play. */
@Composable
fun VideoSetScreen(vm: RemoteViewModel, page: Page.VideoSet) {
    val videos by vm.videos.collectAsStateWithLifecycle()
    val playingUrl by vm.playingUrl.collectAsStateWithLifecycle()
    VideosFrame(vm, page.name) {
        val list = remember(videos, page) {
            videos.orEmpty().filter { it.tab == page.tab && it.group == page.group && it.set == page.name }
        }
        val lines = remember(list) { list.sortedWith(orderFor(page.tab)).map { VideoLine.Item(it) } }
        VideoLines(vm, lines, page.tab, page.group, playingUrl)
    }
}

@Composable
private fun VideosFrame(vm: RemoteViewModel, title: String, content: @Composable androidx.compose.foundation.layout.ColumnScope.() -> Unit) {
    val loading by vm.videosLoading.collectAsStateWithLifecycle()
    val accent = LocalAccent.current
    PageFrame(
        title,
        vm,
        actions = {
            if (loading) CircularProgressIndicator(Modifier.padding(14.dp).size(20.dp), color = accent, strokeWidth = 2.dp)
            else IconButton(onClick = { vm.loadVideos() }) { Icon(Icons.Rounded.Refresh, stringResource(R.string.refresh), tint = Pal.Secondary) }
        },
        content = content,
    )
}

@Composable
private fun androidx.compose.foundation.layout.ColumnScope.VideoLines(vm: RemoteViewModel, lines: List<VideoLine>, tab: String, group: String, playingUrl: String?) {
    val playingId = playingUrl?.takeIf { it.startsWith("video:") }?.removePrefix("video:")
    LazyColumn(Modifier.weight(1f), contentPadding = PaddingValues(bottom = 24.dp)) {
        items(lines, key = { line ->
            when (line) {
                is VideoLine.Group -> "g:" + line.name
                is VideoLine.Set -> "s:" + line.name
                is VideoLine.Item -> "v:" + line.video.id
            }
        }) { line ->
            when (line) {
                is VideoLine.Group -> GroupRow(vm, line, tab, playingId)
                is VideoLine.Set -> SetRow(vm, line, tab, group, playingId)
                is VideoLine.Item -> VideoRow(vm, line.video, tab, line.video.id == playingId)
            }
        }
    }
}

private fun posterOf(vm: RemoteViewModel, videos: List<VideoEntry>): String? =
    videos.firstOrNull { it.hasPoster }?.let { vm.api.videoArtUrl(it.id, 200) }

@Composable
private fun GroupRow(vm: RemoteViewModel, g: VideoLine.Group, tab: String, playingId: String?) {
    // an artist: their photo (the show: its poster); the first video's poster when there's none
    val picture = if (tab == "shows") posterOf(vm, g.videos) else vm.api.artistArtUrl(g.name, 200)
    ListRow(
        title = g.name,
        subtitle = stringResource(R.string.videos_count, g.videos.size),
        marked = playingId != null && g.videos.any { it.id == playingId },
        picture = { Cover(picture, Modifier.size(48.dp)) },
        onClick = { vm.go(Page.VideoGroup(tab, g.name)) },
    )
}

@Composable
private fun SetRow(vm: RemoteViewModel, s: VideoLine.Set, tab: String, group: String, playingId: String?) {
    val year = s.videos.mapNotNull { it.year }.minOrNull()
    ListRow(
        title = s.name,
        subtitle = listOfNotNull(year?.toString(), stringResource(R.string.videos_count, s.videos.size)).joinToString("  ·  "),
        marked = playingId != null && s.videos.any { it.id == playingId },
        picture = { Cover(posterOf(vm, s.videos), Modifier.size(48.dp)) },
        onClick = { vm.go(Page.VideoSet(tab, s.videos.first().group, s.name)) },
    )
}

@Composable
private fun VideoRow(vm: RemoteViewModel, v: VideoEntry, tab: String, playing: Boolean) {
    val title = if (tab == "shows") {
        val number = listOfNotNull(v.season?.let { "S$it" }, v.episode?.let { "E$it" }).joinToString("")
        listOf(number, v.episodeTitle ?: v.title).filter { it.isNotEmpty() }.joinToString(" · ")
    } else v.title
    val details = listOfNotNull(
        v.year?.toString(),
        v.runtimeMin?.takeIf { it > 0 }?.let { stringResource(R.string.videos_minutes, it) },
        if (v.inProgress) stringResource(R.string.videos_in_progress) else if (v.watched) "✓" else null,
    ).joinToString("  ·  ")
    val playFromStart = stringResource(R.string.videos_from_start)
    val play = stringResource(R.string.videos_play)
    val watchHere = stringResource(R.string.watch_here)
    val server by vm.streamServer.collectAsStateWithLifecycle()
    val context = androidx.compose.ui.platform.LocalContext.current
    ListRow(
        title = title,
        subtitle = details,
        marked = playing,
        picture = { Cover(if (v.hasPoster) vm.api.videoArtUrl(v.id, 200) else null, Modifier.size(48.dp)) },
        actions = buildList {
            add(MenuAction(play, Icons.Rounded.PlayArrow) { vm.playVideo(v.id, resume = true) })
            if (v.inProgress) add(MenuAction(playFromStart, Icons.Rounded.Replay) { vm.playVideo(v.id, resume = false) })
            // (the PC's media server on: watched on the phone instead; a DVD's folder can't be streamed)
            if (server != null && tab != "dvd")
                add(MenuAction(watchHere, Icons.Rounded.Smartphone) { vm.watchOnPhone(context, com.htpcplayer.remote.data.StreamServer.lyraVideoId(v.id), title) })
        },
        onClick = { vm.playVideo(v.id, resume = true) },
    )
}

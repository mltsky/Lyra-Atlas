package com.htpcplayer.remote.ui

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.htpcplayer.remote.R

/** One line of the notes, ready to draw. */
private sealed interface NoteLine {
    data class Version(val name: String, val first: Boolean) : NoteLine
    data class Group(val text: String) : NoteLine
    data class Bullet(val text: String, val level: Int) : NoteLine
    data class Para(val text: String) : NoteLine
}

private fun lines(w: RemoteViewModel.WhatsNew): List<NoteLine> {
    val out = mutableListOf<NoteLine>()
    w.releases.forEachIndexed { i, r ->
        out += NoteLine.Version(r.version, i == 0)
        for (raw in r.lines) {
            if (raw.isBlank()) continue
            val indent = raw.length - raw.trimStart().length
            val t = raw.trim()
            when {
                t.startsWith("#") -> out += NoteLine.Group(t.trimStart('#').trim())
                t.startsWith("- ") || t.startsWith("* ") -> out += NoteLine.Bullet(t.drop(2), (indent / 2).coerceAtMost(3))
                t.endsWith(":") && t.length < 90 -> out += NoteLine.Group(t.trimEnd(':'))
                else -> out += NoteLine.Para(t)
            }
        }
    }
    return out
}

private val InlineMd = Regex("""\*\*(.+?)\*\*|`([^`]+)`|(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])|\[([^\]]+)]\([^)]+\)""")

/** **bold**, *italic*, `code` and [text](link) (its text). */
private fun styled(text: String, strong: Color, code: Color): AnnotatedString = buildAnnotatedString {
    var at = 0
    for (m in InlineMd.findAll(text)) {
        append(text.substring(at, m.range.first))
        val g = m.groups
        when {
            g[1] != null -> withStyle(SpanStyle(fontWeight = FontWeight.SemiBold, color = strong)) { append(g[1]!!.value) }
            g[2] != null -> withStyle(SpanStyle(fontFamily = FontFamily.Monospace, color = code)) { append(g[2]!!.value) }
            g[3] != null -> withStyle(SpanStyle(fontStyle = FontStyle.Italic)) { append(g[3]!!.value) }
            g[4] != null -> append(g[4]!!.value)
        }
        at = m.range.last + 1
    }
    append(text.substring(at))
}

/**
 * "What's new": a card over everything with the notes of the versions since the last one used (or the latest ones, from
 * Settings › About). A tap outside, Back or the button closes it.
 */
@Composable
fun WhatsNewCard(vm: RemoteViewModel, w: RemoteViewModel.WhatsNew) {
    val accent = LocalAccent.current
    val notes = remember(w) { lines(w) }
    val shown = remember(w) { Animatable(0f) }
    LaunchedEffect(w) { shown.animateTo(1f, tween(240)) }
    val close = { vm.whatsNew = null }

    Box(
        Modifier
            .fillMaxSize()
            .graphicsLayer { alpha = shown.value }
            .background(Color.Black.copy(alpha = 0.62f))
            .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null) { close() },
        contentAlignment = Alignment.Center,
    ) {
        val shape = RoundedCornerShape(corner(22.dp))
        Column(
            Modifier
                .safeDrawingPadding()
                .padding(horizontal = 18.dp, vertical = 28.dp)
                .fillMaxWidth()
                .fillMaxHeight(0.86f)
                .graphicsLayer {
                    val s = 0.95f + 0.05f * shown.value
                    scaleX = s
                    scaleY = s
                }
                .background(Pal.Panel, shape)
                .border(1.dp, Color.White.copy(alpha = 0.08f), shape)
                .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null) { }   // (a tap on the card stays)
                .padding(start = 22.dp, end = 22.dp, top = 22.dp, bottom = 16.dp),
        ) {
            Text(stringResource(R.string.whats_new), color = Pal.Text, fontSize = 26.sp, fontWeight = FontWeight.SemiBold, fontFamily = LocalTitleFont.current)
            Text(
                if (w.from != null) stringResource(R.string.whats_new_updated, w.from, w.current) else stringResource(R.string.whats_new_version, w.current),
                color = accent, fontSize = 14.sp, modifier = Modifier.padding(top = 2.dp, bottom = 12.dp),
            )
            LazyColumn(Modifier.weight(1f).fillMaxWidth()) {
                items(notes) { line ->
                    when (line) {
                        is NoteLine.Version -> Column {
                            if (!line.first) Box(Modifier.padding(vertical = 16.dp).fillMaxWidth().height(1.dp).background(Color.White.copy(alpha = 0.08f)))
                            Text(line.name, color = Pal.Text, fontSize = 19.sp, fontWeight = FontWeight.SemiBold, fontFamily = LocalTitleFont.current,
                                modifier = Modifier.padding(bottom = 6.dp))
                        }
                        is NoteLine.Group -> Text(styled(line.text, accent, accent), color = accent, fontSize = 15.sp, fontWeight = FontWeight.SemiBold,
                            modifier = Modifier.padding(top = 10.dp, bottom = 3.dp))
                        is NoteLine.Para -> Text(styled(line.text, Pal.Text, accent), color = Pal.Secondary, fontSize = 14.sp, lineHeight = 20.sp,
                            modifier = Modifier.padding(vertical = 4.dp))
                        is NoteLine.Bullet -> Row(Modifier.padding(start = (line.level * 18).dp, top = 3.dp, bottom = 3.dp)) {
                            Box(
                                Modifier.padding(top = 7.dp, end = 11.dp).size(if (line.level == 0) 6.dp else 5.dp)
                                    .background(if (line.level == 0) accent else Pal.Dim, CircleShape)
                            )
                            Text(styled(line.text, Pal.Text, accent), color = if (line.level == 0) Pal.Text else Pal.Secondary,
                                fontSize = if (line.level == 0) 14.5.sp else 14.sp, lineHeight = 20.sp)
                        }
                    }
                }
            }
            Row(Modifier.fillMaxWidth().padding(top = 12.dp), horizontalArrangement = Arrangement.End) {
                Box(
                    Modifier
                        .background(accent, RoundedCornerShape(50))
                        .clickable { close() }
                        .padding(horizontal = 24.dp, vertical = 9.dp),
                ) {
                    Text(stringResource(R.string.whats_new_close), color = Color.White, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                }
            }
            Spacer(Modifier.width(0.dp))
        }
    }
}

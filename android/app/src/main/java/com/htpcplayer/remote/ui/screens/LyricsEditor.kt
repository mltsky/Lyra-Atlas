package com.htpcplayer.remote.ui.screens

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.TextFieldValue
import android.widget.Toast
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import com.htpcplayer.remote.R
import com.htpcplayer.remote.data.LyricsDoc
import com.htpcplayer.remote.ui.LocalAccent
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.corner

/**
 * Editing the playing song's lyrics on the phone: the text as lyrics files write it (synced lines start with their
 * time, [mm:ss.xx]). "Stamp" puts the song's time now at the start of the line the cursor is on (syncing by ear, line by
 * line); "Remove times" makes them plain. "Shift" moves the times earlier or later, as on the PC: every line, or the
 * cursor's line and the ones after it (steps of 0.1 s and 1 s, or a number of seconds typed). Save sends them to the
 * PC, which saves them as it saves its own.
 */
@Composable
fun LyricsEditor(start: String, position: () -> Long, saving: Boolean, onSave: (String) -> Unit, onClose: () -> Unit, playPause: () -> Unit = {}) {
    var value by remember { mutableStateOf(TextFieldValue(start)) }
    // lyrics with no times at all open straight in tap-to-sync: that is what they need, and the text is one tap away
    var tapSync by remember { mutableStateOf(start.lines().none { it.trimStart().startsWith("[") }) }
    if (tapSync) {
        // syncing by tapping: the line to mark big, a tap anywhere marks it; then back to the text, with the times
        val cursorLine = value.text.substring(0, value.selection.start.coerceIn(0, value.text.length)).count { it == '\n' }
        TapSync(value.text, cursorLine, position, playPause) { result ->
            tapSync = false
            if (result != null) value = TextFieldValue(result)
        }
        return
    }
    var shifting by remember { mutableStateOf(false) }
    var fromCursor by remember { mutableStateOf(false) }
    var seconds by remember { mutableStateOf("") }
    val accent = LocalAccent.current
    val context = LocalContext.current
    val noneText = stringResource(R.string.lyrics_shift_none)
    // the times moved by ms (every line, or from the cursor's line on); the cursor stays on its line
    fun shift(ms: Long) {
        val text = value.text
        val line = text.substring(0, value.selection.start.coerceIn(0, text.length)).count { it == '\n' }
        val moved = shiftTimes(text, if (fromCursor) line else 0, ms)
        if (moved == null) {
            Toast.makeText(context, noneText, Toast.LENGTH_SHORT).show()
            return
        }
        val at = moved.split('\n').take(line).sumOf { it.length + 1 }.coerceAtMost(moved.length)
        value = TextFieldValue(moved, TextRange(at))
    }
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false, decorFitsSystemWindows = false)) {
        Column(
            Modifier.fillMaxSize().background(Pal.Background).statusBarsPadding().navigationBarsPadding().imePadding().padding(16.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(bottom = 2.dp)) {
                Text(
                    stringResource(R.string.lyrics_edit), color = Pal.Text, fontSize = 20.sp,
                    fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f),
                )
                TextButton(onClick = onClose) { Text(stringResource(R.string.cancel), color = Pal.Secondary) }
                TextButton(onClick = { onSave(value.text) }, enabled = !saving) {
                    Text(stringResource(if (saving) R.string.saving else R.string.save), color = accent)
                }
            }
            Spacer(Modifier.padding(4.dp))
            Box(
                Modifier.weight(1f).fillMaxWidth()
                    .background(Pal.Panel, RoundedCornerShape(corner(12.dp)))
                    .border(1.dp, Pal.Line, RoundedCornerShape(corner(12.dp)))
                    .padding(12.dp)
                    .verticalScroll(rememberScrollState()),
            ) {
                BasicTextField(
                    value = value,
                    onValueChange = { value = it },
                    textStyle = TextStyle(color = Pal.Text, fontSize = 15.sp, lineHeight = 22.sp, fontFamily = FontFamily.Default),
                    cursorBrush = SolidColor(accent),
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                Modifier.fillMaxWidth().padding(top = 8.dp).horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                // the song's time at the start of the cursor's line (its old time replaced), then the cursor to the next line
                TextButton(onClick = {
                    val text = value.text
                    val at = value.selection.start.coerceIn(0, text.length)
                    val lineStart = text.lastIndexOf('\n', (at - 1).coerceAtLeast(0)).let { if (it < 0 || at == 0) 0 else it + 1 }
                    var lineEnd = text.indexOf('\n', lineStart).let { if (it < 0) text.length else it }
                    val line = text.substring(lineStart, lineEnd).replace(Regex("^\\[\\d+:\\d+(?:[.:]\\d+)?]"), "")
                    val stamped = "[" + LyricsDoc.stamp(position()) + "]" + line
                    val next = text.substring(0, lineStart) + stamped + text.substring(lineEnd)
                    lineEnd = lineStart + stamped.length
                    val cursor = (if (lineEnd < next.length) lineEnd + 1 else lineEnd).coerceAtMost(next.length)
                    value = TextFieldValue(next, TextRange(cursor))
                }) { Text(stringResource(R.string.lyrics_stamp), color = accent) }
                TextButton(onClick = {
                    value = TextFieldValue(value.text.lines().joinToString("\n") { it.replace(Regex("^\\[\\d+:\\d+(?:[.:]\\d+)?]"), "") })
                }) { Text(stringResource(R.string.lyrics_unsync), color = Pal.Secondary) }
                TextButton(onClick = { tapSync = true }) { Text(stringResource(R.string.lyrics_tap_sync), color = accent) }
                TextButton(onClick = { shifting = !shifting }) {
                    Text(stringResource(R.string.lyrics_shift), color = if (shifting) accent else Pal.Secondary)
                }
            }
            if (shifting) {
                // which lines: all, or the cursor's line and the next ones
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    Chip(stringResource(R.string.lyrics_shift_all), !fromCursor, accent) { fromCursor = false }
                    Chip(stringResource(R.string.lyrics_shift_from), fromCursor, accent) { fromCursor = true }
                }
                Row(
                    Modifier.fillMaxWidth().padding(top = 6.dp).horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    for ((label, ms) in listOf("−1 s" to -1000L, "−0.1 s" to -100L, "+0.1 s" to 100L, "+1 s" to 1000L))
                        Chip(label, false, accent) { shift(ms) }
                }
                Row(Modifier.fillMaxWidth().padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    Box(
                        Modifier.weight(1f).background(Pal.Panel, RoundedCornerShape(corner(8.dp)))
                            .border(1.dp, Pal.Line, RoundedCornerShape(corner(8.dp))).padding(horizontal = 10.dp, vertical = 8.dp),
                    ) {
                        if (seconds.isEmpty()) Text(stringResource(R.string.lyrics_shift_seconds), color = Pal.Secondary, fontSize = 14.sp)
                        BasicTextField(
                            value = seconds,
                            onValueChange = { seconds = it.filter { c -> c.isDigit() || c in "-−.," } },
                            singleLine = true,
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Text),
                            textStyle = TextStyle(color = Pal.Text, fontSize = 14.sp),
                            cursorBrush = SolidColor(accent),
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }
                    TextButton(onClick = {
                        val typed = seconds.replace('−', '-').replace(',', '.').toDoubleOrNull()
                        if (typed != null && typed != 0.0) shift(Math.round(typed * 1000))
                    }) { Text(stringResource(R.string.lyrics_shift_apply), color = accent) }
                }
            }
        }
    }
}

@Composable
private fun Chip(text: String, on: Boolean, accent: androidx.compose.ui.graphics.Color, click: () -> Unit) {
    Box(
        Modifier.background(if (on) accent.copy(alpha = 0.22f) else Pal.Panel, RoundedCornerShape(corner(16.dp)))
            .border(1.dp, if (on) accent else Pal.Line, RoundedCornerShape(corner(16.dp)))
            .clickable(onClick = click)
            .padding(horizontal = 12.dp, vertical = 7.dp),
    ) { Text(text, color = if (on) accent else Pal.Text, fontSize = 13.sp) }
}

private val stampAtStart = Regex("^\\[(\\d+):(\\d+)(?:[.:](\\d+))?]")

/** Every time at the start of the lines from [fromLine] on (a line may have several) moved by [ms] (never below 0);
 *  null when there's none to move. Times are written as lyrics files write them, [mm:ss.xx]. */
internal fun shiftTimes(text: String, fromLine: Int, ms: Long): String? {
    var any = false
    val lines = text.split('\n').mapIndexed { i, line ->
        if (i < fromLine) return@mapIndexed line
        var rest = line
        val out = StringBuilder()
        while (true) {
            val m = stampAtStart.find(rest) ?: break
            val (min, sec, frac) = m.destructured
            val fracMs = when (frac.length) { 0 -> 0L; 1 -> frac.toLong() * 100; 2 -> frac.toLong() * 10; else -> frac.take(3).toLong() }
            val t = min.toLong() * 60000 + sec.toLong() * 1000 + fracMs
            out.append('[').append(LyricsDoc.stamp((t + ms).coerceAtLeast(0))).append(']')
            rest = rest.substring(m.value.length)
            any = true
        }
        out.append(rest).toString()
    }
    return if (any) lines.joinToString("\n") else null
}

/**
 * Syncing by tapping: the line to mark big in the middle (the one before it above, the next ones below, fainter); a tap
 * anywhere marks it at the song's time now and goes to the next. Undo goes back one; −0.1 / +0.1 move the last mark;
 * the middle button plays or pauses. Done keeps the times (lines not reached keep theirs), Cancel keeps nothing.
 */
@Composable
private fun TapSync(text: String, from: Int, position: () -> Long, playPause: () -> Unit, done: (String?) -> Unit) {
    val accent = LocalAccent.current
    val source = remember(text) { text.split('\n') }
    val words = remember(source) { source.map { it.replace(Regex("^(\\[\\d+:\\d+(?:[.:]\\d+)?])+"), "") } }
    val oldTimes = remember(source) { source.map { line -> stampAtStart.find(line)?.let { line.substring(0, it.value.length) } } }
    val times = remember(source) { mutableStateListOf<Long?>().apply { repeat(source.size) { add(null) } } }
    // (blank lines are skipped: nothing to sing there)
    fun nextFrom(i: Int): Int { var n = i; while (n < words.size && words[n].isBlank()) n++; return n }
    var index by remember { mutableIntStateOf(nextFrom(from.coerceIn(0, source.size))) }
    val history = remember { mutableStateListOf<Int>() }
    fun result(): String = source.indices.joinToString("\n") { i ->
        val t = times[i]
        when {
            t != null -> "[" + LyricsDoc.stamp(t) + "]" + words[i]
            else -> source[i]
        }
    }
    androidx.activity.compose.BackHandler { done(null) }
    Column(Modifier.fillMaxSize().background(Pal.Background)) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            TextButton(onClick = { done(null) }) { Text(stringResource(R.string.cancel), color = Pal.Secondary) }
            Spacer(Modifier.weight(1f))
            Text("${(index + 1).coerceAtMost(source.size)} / ${source.size}", color = Pal.Secondary, fontSize = 13.sp)
            Spacer(Modifier.weight(1f))
            TextButton(onClick = { done(result()) }) { Text(stringResource(R.string.lyrics_tap_done), color = accent) }
        }
        // the lines: a tap anywhere here marks the big one
        Box(
            Modifier.weight(1f).fillMaxWidth().clickable(interactionSource = remember { MutableInteractionSource() }, indication = null) {
                if (index < source.size) {
                    times[index] = position()
                    history.add(index)
                    index = nextFrom(index + 1)
                }
            },
            contentAlignment = Alignment.Center,
        ) {
            Column(Modifier.fillMaxWidth().padding(horizontal = 24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                val before = history.lastOrNull()
                if (before != null) Text(words[before], color = Pal.Dim, fontSize = 16.sp, textAlign = TextAlign.Center, modifier = Modifier.padding(bottom = 18.dp))
                if (index < source.size) {
                    Text(words[index], color = Pal.Text, fontSize = 28.sp, lineHeight = 34.sp, fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center)
                    oldTimes[index]?.let { Text(it, color = Pal.Dim, fontSize = 12.sp, modifier = Modifier.padding(top = 6.dp)) }
                    var shown = 0
                    var n = index + 1
                    while (n < source.size && shown < 2) {
                        if (words[n].isNotBlank()) {
                            Text(words[n], color = Pal.Secondary.copy(alpha = if (shown == 0) 0.75f else 0.45f), fontSize = 17.sp, textAlign = TextAlign.Center, modifier = Modifier.padding(top = if (shown == 0) 20.dp else 8.dp))
                            shown++
                        }
                        n++
                    }
                } else Text(stringResource(R.string.lyrics_tap_end), color = accent, fontSize = 20.sp, textAlign = TextAlign.Center)
                Text(stringResource(R.string.lyrics_tap_hint), color = Pal.Dim, fontSize = 12.sp, modifier = Modifier.padding(top = 28.dp))
            }
        }
        // undo, nudge the last mark, play / pause
        Row(Modifier.fillMaxWidth().padding(12.dp), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.CenterVertically) {
            Chip(stringResource(R.string.lyrics_tap_undo), false, accent) {
                history.removeLastOrNull()?.let { back -> times[back] = null; index = back }
            }
            Chip("−0.1 s", false, accent) { history.lastOrNull()?.let { i -> times[i] = ((times[i] ?: 0L) - 100).coerceAtLeast(0) } }
            Chip("❚❚ / ▶", false, accent) { playPause() }
            Chip("+0.1 s", false, accent) { history.lastOrNull()?.let { i -> times[i] = (times[i] ?: 0L) + 100 } }
        }
    }
}

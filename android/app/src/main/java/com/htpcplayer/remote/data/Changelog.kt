package com.htpcplayer.remote.data

import android.content.Context

/** One version's notes: its name ("2.2.0") and its lines of Markdown. */
data class ChangelogRelease(val version: String, val lines: List<String>)

/** The app's changelog (assets/changelog.md): the "What's new" card after an update, and Settings › About. */
object Changelog {
    @Volatile private var cached: List<ChangelogRelease>? = null

    /** Every version, the newest first. */
    fun all(context: Context): List<ChangelogRelease> = cached ?: runCatching {
        parse(context.assets.open("changelog.md").bufferedReader().use { it.readText() })
    }.getOrDefault(emptyList()).also { cached = it }

    fun parse(markdown: String): List<ChangelogRelease> {
        val releases = mutableListOf<ChangelogRelease>()
        var version: String? = null
        val lines = mutableListOf<String>()
        fun flush() {
            val v = version ?: return
            while (lines.isNotEmpty() && lines.last().isBlank()) lines.removeAt(lines.lastIndex)
            releases += ChangelogRelease(v, lines.toList())
            lines.clear()
        }
        for (raw in markdown.replace("\r", "").split('\n')) {
            if (raw.startsWith("## ")) {
                flush()
                version = raw.removePrefix("## ").trim().split(' ').first()
                continue
            }
            if (version != null && (lines.isNotEmpty() || raw.isNotBlank())) lines += raw
        }
        flush()
        return releases.sortedWith { a, b -> compare(b.version, a.version) }
    }

    /** "2.10.0" > "2.9.1": compared part by part as numbers. */
    fun compare(a: String, b: String): Int {
        val x = a.split('.').map { it.filter(Char::isDigit).toIntOrNull() ?: 0 }
        val y = b.split('.').map { it.filter(Char::isDigit).toIntOrNull() ?: 0 }
        for (i in 0 until maxOf(x.size, y.size)) {
            val c = (x.getOrElse(i) { 0 }).compareTo(y.getOrElse(i) { 0 })
            if (c != 0) return c
        }
        return 0
    }

    /** The versions after [seen] up to [current], newest first. */
    fun since(context: Context, seen: String, current: String): List<ChangelogRelease> =
        all(context).filter { compare(it.version, seen) > 0 && compare(it.version, current) <= 0 }

    /** The latest versions up to the one running. */
    fun latest(context: Context, current: String, count: Int = 10): List<ChangelogRelease> =
        all(context).filter { compare(it.version, current) <= 0 }.take(count)
}

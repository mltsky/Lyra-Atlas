package com.htpcplayer.remote.download

import android.content.Context
import android.content.Intent
import androidx.core.content.ContextCompat
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import java.util.concurrent.atomic.AtomicLong

enum class JobStatus { Waiting, Listing, Running, Done, Failed, Cancelled }

/** Songs to download: an album, an artist's albums, a playlist, a few songs. */
data class DownloadJob(
    val id: Long,
    val title: String,
    val urls: List<String>,
    /** For a playlist: its name, for the .m3u8 file. */
    val playlistName: String? = null,
    val status: JobStatus = JobStatus.Waiting,
    val filesDone: Int = 0,
    val filesTotal: Int = 0,
    val skipped: Int = 0,
    val bytesDone: Long = 0,
    val bytesTotal: Long = 0,
    val current: String = "",
    val error: String = "",
) {
    val finished: Boolean get() = status == JobStatus.Done || status == JobStatus.Failed || status == JobStatus.Cancelled
}

/** The downloads, in order. The service (DownloadService) takes them one at a time. */
object Downloads {
    private val nextId = AtomicLong(1)
    private val _jobs = MutableStateFlow<List<DownloadJob>>(emptyList())
    val jobs: StateFlow<List<DownloadJob>> = _jobs.asStateFlow()

    fun add(context: Context, title: String, urls: List<String>, playlistName: String? = null) {
        if (urls.isEmpty()) return
        _jobs.update { it + DownloadJob(nextId.getAndIncrement(), title, urls.distinct(), playlistName) }
        start(context)
    }

    fun start(context: Context) {
        ContextCompat.startForegroundService(context, Intent(context, DownloadService::class.java))
    }

    fun cancel(id: Long) = update(id) { if (it.finished) it else it.copy(status = JobStatus.Cancelled, current = "") }

    fun retry(context: Context, id: Long) {
        update(id) { if (it.status == JobStatus.Failed || it.status == JobStatus.Cancelled) it.copy(status = JobStatus.Waiting, error = "") else it }
        start(context)
    }

    fun clearFinished() = _jobs.update { list -> list.filterNot { it.finished } }

    fun isCancelled(id: Long): Boolean = _jobs.value.firstOrNull { it.id == id }?.status == JobStatus.Cancelled

    internal fun next(): DownloadJob? = _jobs.value.firstOrNull { it.status == JobStatus.Waiting }

    internal fun get(id: Long): DownloadJob? = _jobs.value.firstOrNull { it.id == id }

    internal fun update(id: Long, change: (DownloadJob) -> DownloadJob) =
        _jobs.update { list -> list.map { if (it.id == id) change(it) else it } }
}

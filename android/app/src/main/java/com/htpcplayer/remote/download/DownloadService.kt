package com.htpcplayer.remote.download

import android.app.Notification
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.Uri
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import android.os.SystemClock
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.documentfile.provider.DocumentFile
import com.htpcplayer.remote.MainActivity
import com.htpcplayer.remote.R
import com.htpcplayer.remote.RemoteApp
import com.htpcplayer.remote.data.ManifestFile
import com.htpcplayer.remote.net.ApiException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

/**
 * Downloads the songs (and the files beside them) into the folder chosen in the settings, with the PC's folders:
 * "<folder>/Music/Artist/Album/01 Song.flac". A file is written as "name.part" and renamed when complete, so a download
 * that stopped goes on from where it was. Runs in the foreground (a notification) so it keeps going with the screen off.
 */
class DownloadService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var worker: Job? = null
    private var wake: PowerManager.WakeLock? = null
    private var lastNote = 0L

    private val app: RemoteApp get() = application as RemoteApp

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val type = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC else 0
        ServiceCompat.startForeground(this, NOTE_ID, note(getString(R.string.dl_starting), "", 0, 0), type)
        if (worker?.isActive != true) {
            worker = scope.launch {
                acquireWake()
                var done = 0
                var failed = 0
                try {
                    while (true) {
                        val job = Downloads.next() ?: break
                        if (runJob(job)) done++ else failed++
                    }
                } finally {
                    releaseWake()
                    ServiceCompat.stopForeground(this@DownloadService, ServiceCompat.STOP_FOREGROUND_REMOVE)
                    if (done + failed > 0) finishedNote(done, failed)
                    stopSelf()
                }
            }
        }
        return START_NOT_STICKY
    }

    override fun onDestroy() {
        scope.cancel()
        releaseWake()
        super.onDestroy()
    }

    // ================================================================ one download

    /** True: all of it is on the phone (or it was cancelled). */
    private suspend fun runJob(job: DownloadJob): Boolean {
        val prefs = app.prefs
        val api = app.api
        Downloads.update(job.id) { it.copy(status = JobStatus.Listing, error = "") }
        try {
            val tree = prefs.downloadTree
            if (tree.isEmpty()) throw IllegalStateException(getString(R.string.dl_no_folder))
            val root = DocumentFile.fromTreeUri(this, Uri.parse(tree))
            if (root == null || !root.canWrite()) throw IllegalStateException(getString(R.string.dl_folder_lost))

            val files: List<ManifestFile> = api.manifest(job.urls, prefs.downloadExtras)
            val total = files.sumOf { it.size }
            Downloads.update(job.id) { it.copy(status = JobStatus.Running, filesTotal = files.size, bytesTotal = total, filesDone = 0, bytesDone = 0, skipped = 0) }

            val folders = HashMap<String, DocumentFile>()
            var bytesBefore = 0L
            for ((i, f) in files.withIndex()) {
                if (Downloads.isCancelled(job.id)) return true
                val name = targetRel(f).substringAfterLast('/')
                Downloads.update(job.id) { it.copy(current = name, filesDone = i) }
                showProgress(job.title, name, bytesBefore, total)
                val skipped = writeFile(job, root, folders, f, bytesBefore, total)
                bytesBefore += f.size
                Downloads.update(job.id) { it.copy(filesDone = i + 1, bytesDone = bytesBefore, skipped = it.skipped + if (skipped) 1 else 0) }
            }
            if (Downloads.isCancelled(job.id)) return true

            if (job.playlistName != null && prefs.playlistFiles) writePlaylist(root, folders, job, files)
            Downloads.update(job.id) { it.copy(status = JobStatus.Done, current = "") }
            return true
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            val message = when (e) {
                is ApiException -> if (e.code == 401) getString(R.string.dl_not_paired) else e.message ?: ""
                else -> e.message ?: e.javaClass.simpleName
            }
            Downloads.update(job.id) { if (it.status == JobStatus.Cancelled) it else it.copy(status = JobStatus.Failed, error = message, current = "") }
            return false
        }
    }

    /**
     * Where the file goes under the chosen folder: as on the PC, but with the category's folder named as in the settings
     * ("Música/Clássica/Bach/…" → "Classical/Bach/…").
     */
    private fun targetRel(f: ManifestFile): String {
        val prefs = app.prefs
        if (!prefs.renameCategoryFolders || f.base.isEmpty() || f.category.isEmpty()) return f.rel
        val name = prefs.folderName(f.category).trim('/', ' ')
        if (name.isEmpty()) return f.rel
        return when {
            f.rel == f.base -> name
            f.rel.startsWith(f.base + "/") -> name + f.rel.substring(f.base.length)
            else -> f.rel
        }
    }

    /** "Music/Artist/Album" under the chosen folder, made when missing. */
    private fun folderFor(root: DocumentFile, folders: HashMap<String, DocumentFile>, rel: String): DocumentFile {
        if (rel.isEmpty()) return root
        folders[rel]?.let { return it }
        val parentRel = rel.substringBeforeLast('/', "")
        val parent = folderFor(root, folders, parentRel)
        val name = safeName(rel.substringAfterLast('/'))
        val existing = parent.findFile(name)
        val dir = when {
            existing != null && existing.isDirectory -> existing
            else -> parent.createDirectory(name) ?: throw IllegalStateException(getString(R.string.dl_cant_make_folder, name))
        }
        folders[rel] = dir
        return dir
    }

    /** True: skipped (already on the phone with the same size). */
    private fun writeFile(job: DownloadJob, root: DocumentFile, folders: HashMap<String, DocumentFile>, f: ManifestFile, bytesBefore: Long, total: Long): Boolean {
        val prefs = app.prefs
        val rel = targetRel(f)
        val dirRel = rel.substringBeforeLast('/', "")
        val dir = folderFor(root, folders, dirRel)
        val name = safeName(rel.substringAfterLast('/'))
        val existing = dir.findFile(name)
        if (existing != null && existing.isFile && prefs.skipExisting && existing.length() == f.size) return true

        val partName = "$name.part"
        var part = dir.findFile(partName)
        var from = part?.length() ?: 0L
        if (part != null && from > f.size) {
            part.delete()
            part = null
            from = 0L
        }
        if (part == null) {
            part = dir.createFile("application/octet-stream", partName) ?: throw IllegalStateException(getString(R.string.dl_cant_write, name))
            from = 0L
        }
        val target: DocumentFile = part
        val start = from

        if (start < f.size || f.size == 0L) {
            app.api.fileCall(f.path, start).execute().use { r ->
                if (r.code == 416) {
                    target.delete()   // the file changed on the PC: it starts again next time
                    throw ApiException(416, "changed")
                }
                if (!r.isSuccessful) throw ApiException(r.code, "")
                val append = r.code == 206 && start > 0
                val body = r.body ?: throw ApiException(r.code, "no_body")
                contentResolver.openOutputStream(target.uri, if (append) "wa" else "wt").use { out ->
                    if (out == null) throw IllegalStateException(getString(R.string.dl_cant_write, name))
                    var written = if (append) start else 0L
                    val input = body.byteStream()
                    val buffer = ByteArray(128 * 1024)
                    while (true) {
                        if (Downloads.isCancelled(job.id)) return false
                        val n = input.read(buffer)
                        if (n < 0) break
                        out.write(buffer, 0, n)
                        written += n
                        val now = SystemClock.elapsedRealtime()
                        if (now - lastNote > 700) {
                            Downloads.update(job.id) { it.copy(bytesDone = bytesBefore + written) }
                            showProgress(job.title, name, bytesBefore + written, total)
                        }
                    }
                    out.flush()
                }
            }
        }

        existing?.delete()
        if (!target.renameTo(name)) throw IllegalStateException(getString(R.string.dl_cant_write, name))
        return false
    }

    /** "Playlists/<name>.m3u8", with each song's path from there ("../Music/Artist/Album/01 Song.flac"). */
    private fun writePlaylist(root: DocumentFile, folders: HashMap<String, DocumentFile>, job: DownloadJob, files: List<ManifestFile>) {
        val byPath = files.filter { it.kind == "track" }.associateBy { it.path }
        val lines = StringBuilder("#EXTM3U\n")
        for (url in job.urls) {
            val f = byPath[url] ?: continue
            lines.append("../").append(targetRel(f).split('/').joinToString("/") { safeName(it) }).append('\n')
        }
        val dir = folderFor(root, folders, "Playlists")
        val name = safeName(job.playlistName ?: job.title) + ".m3u8"
        dir.findFile(name)?.delete()
        val file = dir.createFile("audio/x-mpegurl", name) ?: return
        // some folders add their own extension: keep the name asked for
        if (file.name != name) file.renameTo(name)
        contentResolver.openOutputStream(file.uri, "wt")?.use { it.write(lines.toString().toByteArray(Charsets.UTF_8)) }
    }

    // ================================================================ notifications

    private fun openApp(): PendingIntent = PendingIntent.getActivity(
        this, 0, Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    private fun note(title: String, text: String, done: Long, total: Long): Notification =
        NotificationCompat.Builder(this, RemoteApp.DOWNLOADS_CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(title)
            .setContentText(text)
            .setOnlyAlertOnce(true)
            .setOngoing(true)
            .setSilent(true)
            .setContentIntent(openApp())
            .apply {
                if (total > 0) setProgress(1000, ((done * 1000) / total).toInt().coerceIn(0, 1000), false)
                else setProgress(0, 0, true)
            }
            .build()

    private fun showProgress(title: String, file: String, done: Long, total: Long) {
        lastNote = SystemClock.elapsedRealtime()
        val percent = if (total > 0) (done * 100 / total).toInt() else 0
        val manager = getSystemService(NotificationManager::class.java) ?: return
        runCatching { manager.notify(NOTE_ID, note(getString(R.string.dl_note_title, title, percent), file, done, total)) }
    }

    private fun finishedNote(done: Int, failed: Int) {
        val manager = getSystemService(NotificationManager::class.java) ?: return
        val text = if (failed == 0) getString(R.string.dl_note_done, done) else getString(R.string.dl_note_failed, done, failed)
        val n = NotificationCompat.Builder(this, RemoteApp.DOWNLOADS_CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(getString(R.string.app_name))
            .setContentText(text)
            .setAutoCancel(true)
            .setContentIntent(openApp())
            .build()
        runCatching { manager.notify(NOTE_DONE_ID, n) }
    }

    private fun acquireWake() {
        val power = getSystemService(PowerManager::class.java) ?: return
        wake = power.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "HtpcRemote:downloads").apply {
            setReferenceCounted(false)
            acquire(6 * 60 * 60 * 1000L)
        }
    }

    private fun releaseWake() {
        runCatching { wake?.takeIf { it.isHeld }?.release() }
        wake = null
    }

    companion object {
        private const val NOTE_ID = 41
        private const val NOTE_DONE_ID = 42

        /** A name Android's folders accept (no \ / : * ? " < > |). */
        fun safeName(name: String): String =
            name.replace(Regex("[\\\\/:*?\"<>|\\u0000-\\u001f]"), "_").trim().trimEnd('.').ifEmpty { "_" }
    }
}

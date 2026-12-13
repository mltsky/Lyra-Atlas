package com.htpcplayer.remote.ui.screens

import android.content.Intent
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.DeleteSweep
import androidx.compose.material.icons.rounded.Refresh
import com.htpcplayer.remote.ui.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.documentfile.provider.DocumentFile
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.ui.corner
import com.htpcplayer.remote.download.DownloadJob
import com.htpcplayer.remote.download.Downloads
import com.htpcplayer.remote.download.JobStatus
import com.htpcplayer.remote.ui.LocalAccent
import com.htpcplayer.remote.ui.PageFrame
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteViewModel
import com.htpcplayer.remote.ui.SettingItem
import com.htpcplayer.remote.ui.formatBytes

/** Picks the downloads' folder (kept, with the right to write in it, until another is picked). */
@Composable
fun rememberFolderPicker(vm: RemoteViewModel): () -> Unit {
    val context = LocalContext.current
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { uri: Uri? ->
        if (uri != null) {
            val flags = Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION
            runCatching { context.contentResolver.takePersistableUriPermission(uri, flags) }
            // the folder chosen before is let go
            val old = vm.prefs.downloadTree
            if (old.isNotEmpty() && old != uri.toString()) {
                runCatching { context.contentResolver.releasePersistableUriPermission(Uri.parse(old), flags) }
            }
            vm.prefs.downloadTree = uri.toString()
        }
    }
    return { launcher.launch(null) }
}

/** The folder's name as Android shows it ("Music"), or "Choose…". */
@Composable
fun folderName(vm: RemoteViewModel): String {
    val context = LocalContext.current
    val changes by vm.prefs.changes.collectAsStateWithLifecycle()
    val tree = vm.prefs.downloadTree
    return remember(tree, changes) {
        if (tree.isEmpty()) null
        else runCatching { DocumentFile.fromTreeUri(context, Uri.parse(tree))?.name }.getOrNull()
    } ?: stringResource(R.string.choose)
}

@Composable
fun DownloadsScreen(vm: RemoteViewModel) {
    val jobs by Downloads.jobs.collectAsStateWithLifecycle()
    val pick = rememberFolderPicker(vm)
    val context = LocalContext.current

    PageFrame(
        stringResource(R.string.downloads),
        vm,
        actions = {
            if (jobs.any { it.finished }) {
                IconButton(onClick = { Downloads.clearFinished() }) { Icon(Icons.Rounded.DeleteSweep, stringResource(R.string.dl_clear), tint = Pal.Secondary) }
            }
        },
    ) {
        LazyColumn(Modifier.fillMaxSize()) {
            item(key = "folder") {
                SettingItem(
                    stringResource(R.string.dl_folder),
                    stringResource(R.string.dl_folder_help),
                    folderName(vm),
                    onClick = pick,
                )
            }
            if (jobs.isEmpty()) {
                item(key = "empty") {
                    Text(
                        stringResource(R.string.dl_empty),
                        color = Pal.Dim,
                        fontSize = 14.sp,
                        modifier = Modifier.padding(horizontal = 18.dp, vertical = 24.dp),
                    )
                }
            }
            items(jobs.reversed(), key = { it.id }) { job ->
                JobCard(job, cancel = { Downloads.cancel(job.id) }, retry = { Downloads.retry(context, job.id) })
            }
            item(key = "end") { Spacer(Modifier.height(20.dp)) }
        }
    }
}

@Composable
private fun JobCard(job: DownloadJob, cancel: () -> Unit, retry: () -> Unit) {
    val accent = LocalAccent.current
    Column(
        Modifier
            .fillMaxWidth()
            .padding(horizontal = 14.dp, vertical = 5.dp)
            .background(Pal.Panel, RoundedCornerShape(corner(6.dp)))
            .padding(14.dp)
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(job.title, color = Pal.Text, fontSize = 16.sp, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                val line = when (job.status) {
                    JobStatus.Waiting -> stringResource(R.string.dl_waiting)
                    JobStatus.Listing -> stringResource(R.string.dl_listing)
                    JobStatus.Running -> stringResource(R.string.dl_running, job.filesDone, job.filesTotal, formatBytes(job.bytesDone), formatBytes(job.bytesTotal))
                    JobStatus.Done -> if (job.skipped > 0) stringResource(R.string.dl_done_skipped, job.filesTotal, job.skipped)
                    else stringResource(R.string.dl_done, job.filesTotal, formatBytes(job.bytesTotal))
                    JobStatus.Failed -> stringResource(R.string.dl_failed, job.error)
                    JobStatus.Cancelled -> stringResource(R.string.dl_cancelled)
                }
                Text(
                    line,
                    color = when (job.status) {
                        JobStatus.Failed -> Pal.Danger
                        JobStatus.Done -> accent
                        else -> Pal.Dim
                    },
                    fontSize = 13.sp,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
                if (job.status == JobStatus.Running && job.current.isNotEmpty()) {
                    Text(job.current, color = Pal.Dim, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
            when {
                !job.finished -> IconButton(onClick = cancel) { Icon(Icons.Rounded.Close, stringResource(R.string.cancel), tint = Pal.Secondary) }
                job.status != JobStatus.Done -> IconButton(onClick = retry) { Icon(Icons.Rounded.Refresh, stringResource(R.string.retry), tint = Pal.Secondary) }
            }
        }
        if (job.status == JobStatus.Running || job.status == JobStatus.Listing) {
            Spacer(Modifier.height(8.dp))
            if (job.bytesTotal > 0) {
                LinearProgressIndicator(
                    progress = { (job.bytesDone.toFloat() / job.bytesTotal).coerceIn(0f, 1f) },
                    color = accent,
                    trackColor = Pal.Line,
                    modifier = Modifier.fillMaxWidth(),
                )
            } else {
                LinearProgressIndicator(color = accent, trackColor = Pal.Line, modifier = Modifier.fillMaxWidth())
            }
        }
    }
}

package com.htpcplayer.remote.media

import android.app.Notification
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.graphics.Bitmap
import android.graphics.drawable.BitmapDrawable
import android.os.Build
import android.os.IBinder
import android.os.SystemClock
import android.support.v4.media.MediaMetadataCompat
import android.support.v4.media.session.MediaSessionCompat
import android.support.v4.media.session.PlaybackStateCompat
import androidx.compose.ui.graphics.toArgb
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import coil.imageLoader
import coil.request.ImageRequest
import coil.request.SuccessResult
import com.htpcplayer.remote.MainActivity
import com.htpcplayer.remote.R
import com.htpcplayer.remote.RemoteApp
import com.htpcplayer.remote.data.PlayerState
import com.htpcplayer.remote.net.ApiException
import com.htpcplayer.remote.ui.AlbumColorReader
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import org.json.JSONObject

/**
 * The PC's song in a notification and on the lock screen, with previous, play/pause and next (and the bar, to seek).
 * It keeps its own line to the PC, so it follows the song with the app closed. The notification takes the cover's color
 * (dark, like the app's background). Off in Settings › Now playing; ✕ in the notification closes it until the app opens.
 */
class MediaService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var listener: Job? = null
    private lateinit var session: MediaSessionCompat
    private var state = PlayerState()
    private var coverUrl = ""
    private var cover: Bitmap? = null
    private var color = 0xFF17181D.toInt()
    private var shownKey = ""

    private val app: RemoteApp get() = application as RemoteApp

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        session = MediaSessionCompat(this, "HtpcRemote").apply {
            setCallback(object : MediaSessionCompat.Callback() {
                override fun onPlay() = send("/api/play")
                override fun onPause() = send("/api/pause")
                override fun onSkipToNext() = send("/api/next")
                override fun onSkipToPrevious() = send("/api/prev")
                override fun onSeekTo(pos: Long) = send("/api/seek", "position" to pos)
                override fun onStop() = close()
            })
            setSessionActivity(openApp())
            isActive = true
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_CLOSE -> {
                close()
                return START_NOT_STICKY
            }
            ACTION_EXIT -> {
                // the notification swiped away (or its close button): the app closes too
                close()
                com.htpcplayer.remote.RemoteApp.requests.tryEmit(Unit)
                return START_NOT_STICKY
            }
            ACTION_PREV -> send("/api/prev")
            ACTION_NEXT -> send("/api/next")
            ACTION_PLAY_PAUSE -> send(if (state.playing) "/api/pause" else "/api/play")
        }
        val type = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK else 0
        runCatching { ServiceCompat.startForeground(this, NOTE_ID, note(), type) }
        if (listener?.isActive != true) listener = scope.launch { listen() }
        return START_NOT_STICKY
    }

    override fun onDestroy() {
        scope.cancel()
        session.isActive = false
        session.release()
        super.onDestroy()
    }

    private fun close() {
        listener?.cancel()
        ServiceCompat.stopForeground(this, ServiceCompat.STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    private fun send(path: String, vararg params: Pair<String, Any?>) {
        scope.launch {
            try {
                show(app.api.command(path, params.toMap()))
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                // the next state from the PC says how it is
            }
        }
    }

    /** The PC's live state, again and again (the line can drop: Wi-Fi, the PC asleep). */
    private suspend fun listen() {
        while (scope.isActive) {
            if (!app.prefs.paired || !app.prefs.mediaNotification) {
                close()
                return
            }
            try {
                show(app.api.state())
                app.api.listen { name, data ->
                    if (name == "state") {
                        val s = runCatching { PlayerState.from(JSONObject(data), SystemClock.elapsedRealtime()) }.getOrNull()
                        if (s != null) scope.launch { show(s) }
                    }
                }
            } catch (e: CancellationException) {
                throw e
            } catch (e: ApiException) {
                if (e.code == 401) {
                    close()
                    return
                }
            } catch (e: Exception) {
                // tries again
            }
            delay(4000)
        }
    }

    /** The session (lock screen, the phone's media controls) and the notification, when what they show changed. */
    private fun show(s: PlayerState) {
        val before = state
        state = s
        val t = s.track
        val url = t?.url ?: ""
        if (url != coverUrl) {
            coverUrl = url
            cover = null
            if (url.isNotEmpty()) loadCover(url)
        }
        if (t != null && (before.track?.url != url || before.track?.title != t.title)) {
            session.setMetadata(metadata(s))
        }
        // the position: when playing, the phone moves it on by itself
        val playback = PlaybackStateCompat.Builder()
            .setActions(
                PlaybackStateCompat.ACTION_PLAY or PlaybackStateCompat.ACTION_PAUSE or PlaybackStateCompat.ACTION_PLAY_PAUSE or
                    PlaybackStateCompat.ACTION_SKIP_TO_NEXT or PlaybackStateCompat.ACTION_SKIP_TO_PREVIOUS or
                    PlaybackStateCompat.ACTION_SEEK_TO or PlaybackStateCompat.ACTION_STOP
            )
            .setState(
                when {
                    t == null -> PlaybackStateCompat.STATE_STOPPED
                    s.playing -> PlaybackStateCompat.STATE_PLAYING
                    else -> PlaybackStateCompat.STATE_PAUSED
                },
                s.positionMs,
                if (s.playing) 1f else 0f,
                SystemClock.elapsedRealtime(),
            )
            .build()
        session.setPlaybackState(playback)

        val key = "$url|${t?.title}|${s.playing}|${cover != null}|$color"
        if (key != shownKey) {
            shownKey = key
            val manager = getSystemService(NotificationManager::class.java)
            runCatching { manager?.notify(NOTE_ID, note()) }
        }
    }

    private fun metadata(s: PlayerState): MediaMetadataCompat {
        val t = s.track
        return MediaMetadataCompat.Builder()
            .putString(MediaMetadataCompat.METADATA_KEY_TITLE, t?.title ?: "")
            .putString(MediaMetadataCompat.METADATA_KEY_ARTIST, t?.artist ?: "")
            .putString(MediaMetadataCompat.METADATA_KEY_ALBUM, t?.album ?: "")
            .putLong(MediaMetadataCompat.METADATA_KEY_DURATION, s.durationMs)
            .apply { cover?.let { putBitmap(MediaMetadataCompat.METADATA_KEY_ALBUM_ART, it) } }
            .build()
    }

    /** The cover (for the notification, the lock screen and the color). */
    private fun loadCover(url: String) {
        scope.launch {
            val address = app.api.artUrl(url, 512)
            val bitmap = runCatching {
                val result = imageLoader.execute(ImageRequest.Builder(this@MediaService).data(address).size(512).allowHardware(false).build())
                ((result as? SuccessResult)?.drawable as? BitmapDrawable)?.bitmap
            }.getOrNull()
            val colors = AlbumColorReader.read(this@MediaService, address)
            if (coverUrl != url) return@launch
            cover = bitmap
            colors?.gradient?.firstOrNull()?.let { color = it.toArgb() }
            session.setMetadata(metadata(state))
            shownKey = ""
            show(state)
        }
    }

    private fun openApp(): PendingIntent = PendingIntent.getActivity(
        this, 1, Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    private fun action(name: String, code: Int): PendingIntent = PendingIntent.getService(
        this, code, Intent(this, MediaService::class.java).setAction(name),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    private fun note(): Notification {
        val t = state.track
        return NotificationCompat.Builder(this, RemoteApp.MEDIA_CHANNEL)
            .setSmallIcon(R.drawable.ic_note_app)
            .setContentTitle(t?.title ?: getString(R.string.app_name))
            .setContentText(t?.artist ?: getString(R.string.nothing_playing))
            .setSubText(t?.album?.takeIf { it.isNotBlank() })
            .setLargeIcon(cover)
            .setContentIntent(openApp())
            .setDeleteIntent(action(ACTION_EXIT, 15))
            .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
            .setOnlyAlertOnce(true)
            .setSilent(true)
            .setOngoing(false)   // (it can always be swiped away: that closes the app)
            .setColorized(true)
            .setColor(color)
            .addAction(R.drawable.ic_note_prev, getString(R.string.previous), action(ACTION_PREV, 11))
            .addAction(
                if (state.playing) R.drawable.ic_note_pause else R.drawable.ic_note_play,
                getString(if (state.playing) R.string.pause else R.string.play),
                action(ACTION_PLAY_PAUSE, 12),
            )
            .addAction(R.drawable.ic_note_next, getString(R.string.next), action(ACTION_NEXT, 13))
            .addAction(R.drawable.ic_note_close, getString(R.string.close), action(ACTION_EXIT, 15))
            .setStyle(
                androidx.media.app.NotificationCompat.MediaStyle()
                    .setMediaSession(session.sessionToken)
                    .setShowActionsInCompactView(0, 1, 2)
            )
            .build()
    }

    companion object {
        private const val NOTE_ID = 51
        private const val ACTION_PREV = "com.htpcplayer.remote.PREV"
        private const val ACTION_NEXT = "com.htpcplayer.remote.NEXT"
        private const val ACTION_PLAY_PAUSE = "com.htpcplayer.remote.PLAY_PAUSE"
        private const val ACTION_CLOSE = "com.htpcplayer.remote.CLOSE"
        private const val ACTION_EXIT = "com.htpcplayer.remote.EXIT"

        fun start(context: Context) {
            runCatching { ContextCompat.startForegroundService(context, Intent(context, MediaService::class.java)) }
        }

        fun stop(context: Context) {
            runCatching { context.startService(Intent(context, MediaService::class.java).setAction(ACTION_CLOSE)) }
        }
    }
}

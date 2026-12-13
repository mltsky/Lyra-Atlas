package com.htpcplayer.remote

import android.app.Application
import android.app.NotificationChannel
import android.app.NotificationManager
import coil.ImageLoader
import coil.ImageLoaderFactory
import coil.disk.DiskCache
import coil.memory.MemoryCache
import com.htpcplayer.remote.data.Prefs
import com.htpcplayer.remote.net.Api

/** The app: its settings, the PC's API, the downloads' notification channel and the covers' cache. */
class RemoteApp : Application(), ImageLoaderFactory {

    lateinit var prefs: Prefs
        private set
    lateinit var api: Api
        private set

    override fun onCreate() {
        super.onCreate()
        prefs = Prefs(this)
        api = Api(prefs)
        val manager = getSystemService(NotificationManager::class.java)
        manager?.createNotificationChannel(
            NotificationChannel(DOWNLOADS_CHANNEL, getString(R.string.dl_channel), NotificationManager.IMPORTANCE_LOW)
        )
        manager?.createNotificationChannel(
            NotificationChannel(MEDIA_CHANNEL, getString(R.string.media_channel), NotificationManager.IMPORTANCE_LOW).apply {
                setShowBadge(false)
            }
        )
    }

    /** Covers are kept on the phone (up to 250 MB), so the library scrolls without asking the PC again. */
    override fun newImageLoader(): ImageLoader = ImageLoader.Builder(this)
        // covers in memory: a smaller share of the app's memory, and in 16-bit color (half the bytes; covers have no
        // see-through parts, and a blurred or small cover doesn't show the difference)
        .memoryCache { MemoryCache.Builder(this).maxSizePercent(0.15).build() }
        .allowRgb565(true)
        .diskCache { DiskCache.Builder().directory(cacheDir.resolve("covers")).maxSizeBytes(250L * 1024 * 1024).build() }
        .respectCacheHeaders(false)
        .crossfade(true)
        .build()

    companion object {
        const val DOWNLOADS_CHANNEL = "downloads"
        const val MEDIA_CHANNEL = "media"

        /** The app is asked to close (the exit button, or the notification swiped away): its screens finish. */
        val requests = kotlinx.coroutines.flow.MutableSharedFlow<Unit>(extraBufferCapacity = 1)

        fun exit(context: android.content.Context) {
            com.htpcplayer.remote.media.MediaService.stop(context)
            requests.tryEmit(Unit)
        }
    }
}

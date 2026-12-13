package com.htpcplayer.remote

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.SystemBarStyle
import androidx.activity.enableEdgeToEdge
import android.graphics.Color
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.core.content.ContextCompat
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.launch
import com.htpcplayer.remote.ui.RemoteRoot
import com.htpcplayer.remote.ui.RemoteTheme
import androidx.compose.runtime.getValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.ui.RemoteViewModel

class MainActivity : ComponentActivity() {
    override fun attachBaseContext(newBase: android.content.Context) {
        super.attachBaseContext(LocaleWrap.wrap(newBase))
    }

    private val vm: RemoteViewModel by viewModels()

    private val askNotifications = registerForActivityResult(ActivityResultContracts.RequestPermission()) { }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // the app reaches under the phone's bars (its background shows through them; the content keeps clear of them)
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.dark(Color.TRANSPARENT),
        )
        if (Build.VERSION.SDK_INT >= 29) {
            window.isNavigationBarContrastEnforced = false
            window.isStatusBarContrastEnforced = false
        }
        // the downloads' progress shows in a notification
        if (Build.VERSION.SDK_INT >= 33 &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            askNotifications.launch(Manifest.permission.POST_NOTIFICATIONS)
        }
        // asked to close (the exit button, the notification swiped away): the app's screens go
        lifecycleScope.launch {
            com.htpcplayer.remote.RemoteApp.requests.collect { finishAndRemoveTask() }
        }
        setContent {
            // the light or dark theme (Settings › Look › Theme), and the layout chosen (Settings › Look › Layout)
            val changes by vm.prefs.changes.collectAsStateWithLifecycle()
            RemoteTheme(light = changes >= 0 && com.htpcplayer.remote.ui.isLightTheme(vm.prefs.theme)) {
                RemoteRoot(vm)
            }
        }
    }

    override fun onStart() {
        super.onStart()
        vm.onForeground(true)
        // the controls in a notification and on the lock screen (MediaService)
        if (vm.prefs.paired && vm.prefs.mediaNotification) com.htpcplayer.remote.media.MediaService.start(this)
    }

    override fun onStop() {
        vm.onForeground(false)
        super.onStop()
    }
}

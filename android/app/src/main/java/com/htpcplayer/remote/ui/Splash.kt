package com.htpcplayer.remote.ui

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import coil.compose.AsyncImage
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * The opening screen: the library's covers side by side, darkened and slowly growing, with the app's name (Settings ›
 * Look) in the middle. It fades away after a moment; a tap ends it at once.
 */
@Composable
fun Splash(vm: RemoteViewModel, onDone: () -> Unit) {
    val library by vm.library.collectAsStateWithLifecycle()
    val shown = remember { Animatable(1f) }
    val grow = remember { Animatable(1f) }
    LaunchedEffect(Unit) {
        launch { grow.animateTo(1.08f, tween(2200, easing = LinearEasing)) }
        delay(1500)
        shown.animateTo(0f, tween(450))
        onDone()
    }

    // up to 15 covers, from every category, a different choice each time (the library kept from last time)
    val covers = remember(library != null) {
        val lib = library ?: return@remember emptyList()
        lib.categories.flatMap { lib.category(it).albums }
            .map { it.coverTrack }
            .filter { it.isNotEmpty() }
            .shuffled()
            .take(15)
    }
    val columns = 3
    val rows = 5
    val none = remember { MutableInteractionSource() }
    Box(
        Modifier
            .fillMaxSize()
            .graphicsLayer { alpha = shown.value }
            .background(Pal.Background)
            .clickable(interactionSource = none, indication = null) { onDone() },
    ) {
        if (covers.isNotEmpty()) {
            Column(
                Modifier
                    .fillMaxSize()
                    .graphicsLayer {
                        scaleX = grow.value
                        scaleY = grow.value
                    },
            ) {
                for (r in 0 until rows) {
                    Row(Modifier.weight(1f).fillMaxWidth()) {
                        for (c in 0 until columns) {
                            val url = covers.getOrNull((r * columns + c) % covers.size)
                            Box(Modifier.weight(1f).fillMaxSize().background(Pal.PanelHigh)) {
                                if (url != null) {
                                    AsyncImage(
                                        model = vm.artUrl(url),
                                        contentDescription = null,
                                        contentScale = ContentScale.Crop,
                                        modifier = Modifier.fillMaxSize(),
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
        // darkened, more so in the middle where the name is
        Box(
            Modifier
                .fillMaxSize()
                .background(
                    Brush.verticalGradient(
                        0f to Color.Black.copy(alpha = 0.62f),
                        0.5f to Color.Black.copy(alpha = 0.8f),
                        1f to Color.Black.copy(alpha = 0.62f),
                    )
                )
        )
        Text(
            vm.prefs.appName.ifBlank { "Lyra Remote" },
            color = Pal.Text,
            fontSize = 30.sp,
            fontWeight = FontWeight.Bold,
            fontFamily = LocalTitleFontBold.current,
            letterSpacing = 1.sp,
            textAlign = TextAlign.Center,
            modifier = Modifier.align(Alignment.Center).padding(horizontal = 32.dp),
        )
    }
}

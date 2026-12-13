package com.htpcplayer.remote.ui

import android.app.Activity
import android.os.Build
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.Crossfade
import androidx.compose.animation.EnterTransition
import androidx.compose.animation.ExitTransition
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.blur
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.layer.drawLayer
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import coil.compose.AsyncImage
import com.htpcplayer.remote.R
import com.htpcplayer.remote.ui.screens.AlbumScreen
import com.htpcplayer.remote.ui.screens.ArtistScreen
import com.htpcplayer.remote.ui.screens.ConnectScreen
import com.htpcplayer.remote.ui.screens.DownloadsScreen
import com.htpcplayer.remote.ui.screens.LibraryScreen
import com.htpcplayer.remote.ui.screens.LyricsScreen
import com.htpcplayer.remote.ui.screens.MenuScreen
import com.htpcplayer.remote.ui.screens.NowPlayingScreen
import com.htpcplayer.remote.ui.screens.PlaylistScreen
import com.htpcplayer.remote.ui.screens.PlaylistsScreen
import com.htpcplayer.remote.ui.screens.QueueScreen
import com.htpcplayer.remote.ui.screens.SettingsScreen
import com.htpcplayer.remote.ui.screens.SettingsSectionScreen
import kotlinx.coroutines.delay

@Composable
fun RemoteRoot(vm: RemoteViewModel) {
    val link by vm.link.collectAsStateWithLifecycle()
    val error by vm.linkError.collectAsStateWithLifecycle()
    val changes by vm.prefs.changes.collectAsStateWithLifecycle()

    // back: the page before; on the first page, the app goes away at once (one press)
    val view = LocalView.current
    BackHandler(enabled = true) {
        if (!vm.back()) (view.context as? Activity)?.moveTaskToBack(true)
    }
    SystemBars(changes >= 0 && vm.prefs.hideBars)

    // the text: fonts, size, capitals (Settings › Text)
    val p = vm.prefs
    val uiFont = remember(changes) { fontFamilyOf(p.uiFont) }
    val titleFont = remember(changes) { fontFamilyOf(p.titleFont) }
    val titleFontBold = remember(changes) { fontFamilyOf(p.titleFont, bold = true) }
    val density = androidx.compose.ui.platform.LocalDensity.current
    val scaled = androidx.compose.ui.unit.Density(density.density, density.fontScale * p.textScale.coerceIn(0.8f, 1.4f))
    val rows = when (p.rowSize) {
        "compact" -> RowLook(52.dp, 38.dp, p.listCovers)
        "large" -> RowLook(76.dp, 60.dp, p.listCovers)
        else -> RowLook(64.dp, 48.dp, p.listCovers)
    }
    CompositionLocalProvider(
        LocalIconTheme provides p.iconTheme,
        LocalCornerScale provides when (p.corners) {
            "square" -> 0f
            "slight" -> 0.4f
            else -> 1f
        },
        LocalRowLook provides rows,
        LocalMotion provides p.highlightMotion,
        LocalPageButtonCards provides p.pageButtonCards,
        LocalTitleFont provides titleFont,
        LocalTitleFontBold provides titleFontBold,
        LocalCaps provides Caps(p.capsTabs, p.capsMenu, p.capsHeaders),
        LocalBottomFade provides !p.hideBars,
        androidx.compose.ui.platform.LocalDensity provides scaled,
        androidx.compose.material3.LocalTextStyle provides androidx.compose.material3.LocalTextStyle.current.copy(fontFamily = uiFont),
    ) {
        RootContent(vm, link, error, changes)
    }
}

@Composable
private fun RootContent(vm: RemoteViewModel, link: Link, error: String, changes: Int) {

    Box(
        Modifier
            .fillMaxSize()
            .background(Pal.Background)
    ) {
        if (link == Link.Unpaired) {
            Box(Modifier.fillMaxSize().safeDrawingPadding()) { ConnectScreen(vm) }
        } else {
            val page = vm.page
            val base by animateColorAsState(baseAccent(vm), tween(500), label = "accent")
            val colored = changes >= 0 && vm.prefs.categoryColors   // the library's pages in their category's color
            val accent = when {
                colored && page is Page.Artist -> categoryColor(page.category)
                colored && page is Page.Album -> categoryColor(page.category)
                colored && page == Page.Library -> categoryColor(vm.category)
                else -> base
            }
            // the mini player's background, behind everything (also behind the phone's bars)
            Backdrop(vm, page)
            CompositionLocalProvider(
                LocalAccent provides accent,
                LocalDecor provides if (vm.prefs.whiteDecor) Pal.Text else accent,
                LocalMenuColor provides menuColor(vm),
                LocalMenuStyle provides vm.prefs.menuStyle,
            ) {
                // the sparkles over the background (Settings › Look)
                if (vm.prefs.sparkles) Sparkles(accent, vm.prefs.sparkleStyle)
                // a menu open: the page behind it blurred and darker
                // (menus from below: only the part behind the panel, see sheetBlur)
                val sheetMenus = vm.prefs.menuStyle == "sheet"
                val shaded = MenuShade.open.intValue > 0 && !sheetMenus
                val shade = androidx.compose.animation.core.animateFloatAsState(if (shaded) 1f else 0f, tween(200), label = "shade")
                // (read while drawing, not here: the page isn't composed again on every frame of the menu's animation)
                val blur = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) Modifier.graphicsLayer {
                    val r = 7.dp.toPx() * shade.value
                    renderEffect = if (r > 0.5f) androidx.compose.ui.graphics.BlurEffect(r, r, androidx.compose.ui.graphics.TileMode.Clamp) else null
                } else Modifier
                val sheetTint = if (vm.prefs.menuAlbumColor) vm.albumColors.collectAsStateWithLifecycle().value?.gradient?.firstOrNull() else null
                Column(Modifier.fillMaxSize().then(blur).sheetBlur(MenuShade.sheet, sheetTint).safeDrawingPadding()) {
                    if (link != Link.Online) ConnectionBar(link, error) { vm.connect() }
                    Box(Modifier.weight(1f)) {
                        val animate = vm.prefs.animations
                        AnimatedContent(
                            targetState = page,
                            transitionSpec = {
                                when {
                                    !animate -> EnterTransition.None togetherWith ExitTransition.None
                                    // the library's swipe to the menu: the menu slides in from the left, the library out right
                                    vm.motion == "fromLeft" ->
                                        androidx.compose.animation.slideInHorizontally(tween(280)) { -it } togetherWith
                                            androidx.compose.animation.slideOutHorizontally(tween(280)) { it }
                                    else -> fadeIn(tween(240, delayMillis = 60)) togetherWith fadeOut(tween(160))
                                }
                            },
                            label = "page",
                        ) { shown ->
                            when (shown) {
                                Page.NowPlaying -> NowPlayingScreen(vm)
                                Page.Menu -> MenuScreen(vm)
                                Page.Library -> LibraryScreen(vm)
                                is Page.Artist -> ArtistScreen(vm, shown)
                                is Page.Album -> AlbumScreen(vm, shown)
                                Page.Queue -> QueueScreen(vm)
                                Page.Playlists -> PlaylistsScreen(vm)
                                is Page.PlaylistPage -> PlaylistScreen(vm, shown)
                                Page.Lyrics -> LyricsScreen(vm)
                                Page.Videos -> com.htpcplayer.remote.ui.screens.VideosScreen(vm)
                                is Page.VideoGroup -> com.htpcplayer.remote.ui.screens.VideoGroupScreen(vm, shown)
                                is Page.VideoSet -> com.htpcplayer.remote.ui.screens.VideoSetScreen(vm, shown)
                                Page.PhoneVideos -> com.htpcplayer.remote.ui.screens.PhoneVideosScreen(vm)
                                is Page.PhoneVideoGroup -> com.htpcplayer.remote.ui.screens.PhoneVideoGroupScreen(vm, shown)
                                Page.Downloads -> DownloadsScreen(vm)
                                Page.Settings -> SettingsScreen(vm)
                                is Page.SettingsSection -> SettingsSectionScreen(vm, shown.id)
                            }
                        }
                    }
                }
            }
        }
        val dark by androidx.compose.animation.core.animateFloatAsState(
            if (MenuShade.open.intValue > 0 && vm.prefs.menuStyle != "sheet") 0.55f else 0f, tween(200), label = "dark")
        if (dark > 0f) Box(Modifier.fillMaxSize().background(Color.Black.copy(alpha = dark)))
        ToastHost(vm, Modifier.align(Alignment.BottomCenter).safeDrawingPadding())

        // "What's new" after an update (and from Settings › About); under the opening screen until it's gone
        LaunchedEffect(Unit) { vm.checkWhatsNew() }
        vm.whatsNew?.let { WhatsNewCard(vm, it) }

        // the opening screen (Settings › Look), once each time the app is opened
        var opened by androidx.compose.runtime.saveable.rememberSaveable { mutableStateOf(false) }
        if (!opened && link != Link.Unpaired && vm.prefs.splash) Splash(vm) { opened = true }
    }
}

/** The accent everywhere but the library's pages: the PC's theme, the cover's color or the category's (Settings). */
@Composable
fun baseAccent(vm: RemoteViewModel): Color {
    val theme by vm.pcTheme.collectAsStateWithLifecycle()
    val colors by vm.albumColors.collectAsStateWithLifecycle()
    val nowTrack by vm.nowTrack.collectAsStateWithLifecycle()
    val library by vm.library.collectAsStateWithLifecycle()
    val changes by vm.prefs.changes.collectAsStateWithLifecycle()
    val pc = theme?.let { Color(it.accent) }
    if (changes < 0) return Pal.Modern
    return when (vm.prefs.accentSource) {
        "album" -> colors?.accent ?: pc ?: Pal.Modern
        "category" -> nowTrack?.url?.let { library?.byUrl?.get(it) }?.let { categoryColor(it.category) } ?: Pal.Modern
        else -> pc ?: Pal.Modern
    }
}

/** The background of the mini player: the cover blurred, the album's colors, the artist's photo, or none; dimmed. */
@Composable
private fun Backdrop(vm: RemoteViewModel, page: Page) {
    val theme by vm.pcTheme.collectAsStateWithLifecycle()
    val colors by vm.albumColors.collectAsStateWithLifecycle()
    val nowTrack by vm.nowTrack.collectAsStateWithLifecycle()
    val library by vm.library.collectAsStateWithLifecycle()
    val changes by vm.prefs.changes.collectAsStateWithLifecycle()

    val chosen = if (changes >= 0) vm.prefs.background else "pc"
    val picked = if (chosen == "pc") theme?.miniBackground ?: "cover" else chosen
    // an album's page always has its own cover behind it, whatever background is chosen for the rest
    val mode = if (page is Page.Album) "cover" else picked
    val dimSetting = vm.prefs.backgroundDim
    val dim = (if (dimSetting < 0f) theme?.miniDim ?: 0.55f else dimSetting).coerceIn(0f, 0.92f)
    if (mode == "none") return

    val t = nowTrack
    val known = t?.let { library?.byUrl?.get(it.url) }
    // an album's page shows that album's cover
    val albumCover = (page as? Page.Album)?.let { library?.category(it.category)?.album(it.key)?.coverTrack }
    val coverUrl = when {
        !albumCover.isNullOrEmpty() -> vm.api.artUrl(albumCover, 96)
        t != null -> vm.api.artUrl(known?.coverUrl ?: t.url, 96)
        else -> null
    }
    // an artist's page shows that artist's photo (a franchise's: its soundtrack pictures); else the one playing
    val artistPage = page as? Page.Artist
    val artist = artistPage?.name ?: known?.shownAlbumArtist ?: t?.artist ?: ""
    // a soundtrack: the game's, show's or franchise's pictures (from the PC) instead of the composer's photo
    val soundtrackSong = when {
        artistPage != null && artistPage.category == "soundtracks" ->
            library?.category("soundtracks")?.artist(artistPage.name)?.albums?.firstOrNull()?.tracks?.firstOrNull()?.url
        artistPage == null && known?.category == "soundtracks" -> known?.url
        else -> null
    }
    val photo = when {
        soundtrackSong != null -> vm.api.backdropUrl(soundtrackSong, 600)
        artist.isNotEmpty() -> vm.api.artistArtUrl(artist, 300)
        else -> null
    }
    // the artist's page always shows the photo; elsewhere only with the "artist's photo" background
    val usePhoto = mode == "artist" || artistPage != null

    val key = when {
        usePhoto -> "artist:$photo|$coverUrl"
        mode == "colors" -> "colors:" + (colors?.gradient?.joinToString { it.value.toString() } ?: coverUrl)
        else -> "cover:$coverUrl"
    }
    Crossfade(targetState = key, animationSpec = tween(700), label = "backdrop") { k ->
        Box(Modifier.fillMaxSize()) {
            when {
                k.startsWith("colors:") && colors != null -> {
                    val g = colors!!.gradient
                    Box(Modifier.fillMaxSize().background(Brush.linearGradient(g)))
                }
                else -> {
                    if (coverUrl != null) BlurredImage(coverUrl, vm.prefs.backgroundBlur.toInt())
                    if (k.startsWith("artist:") && photo != null) BlurredImage(photo, (vm.prefs.backgroundBlur / 2f).toInt())
                }
            }
            Box(Modifier.fillMaxSize().background(Pal.Shade.copy(alpha = if (mode == "colors") dim * 0.65f else (if (Pal.light) (dim + 0.25f).coerceAtMost(0.9f) else dim))))
        }
    }
}

/** A picture filling the screen, blurred (small pictures scaled up are soft on older phones too). */
@Composable
private fun BlurredImage(url: String, radius: Int) {
    val blur = if (radius > 0 && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) Modifier.blur(radius.dp) else Modifier
    AsyncImage(
        model = url,
        contentDescription = null,
        contentScale = ContentScale.Crop,
        modifier = Modifier.fillMaxSize().then(blur),
    )
}

/** The phone's status and navigation bars: shown, or hidden until a swipe from the edge. */
@Composable
private fun SystemBars(hide: Boolean) {
    val view = LocalView.current
    val light = Pal.light
    LaunchedEffect(hide, light) {
        val window = (view.context as? Activity)?.window ?: return@LaunchedEffect
        val controller = WindowCompat.getInsetsController(window, view)
        // (the bars' icons dark on the light theme, light on the dark one)
        controller.isAppearanceLightStatusBars = light
        controller.isAppearanceLightNavigationBars = light
        if (hide) {
            controller.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            controller.hide(WindowInsetsCompat.Type.systemBars())
        } else {
            controller.show(WindowInsetsCompat.Type.systemBars())
        }
    }
}

/** "Connecting…" / "Can't reach the PC (tap to try again)". */
@Composable
private fun ConnectionBar(link: Link, error: String, retry: () -> Unit) {
    val text = when (link) {
        Link.Connecting -> stringResource(R.string.link_connecting)
        else -> stringResource(R.string.link_offline) + if (error.isNotEmpty()) " · $error" else ""
    }
    Row(
        Modifier
            .fillMaxWidth()
            .background(if (link == Link.Connecting) Pal.PanelHigh.copy(alpha = 0.85f) else Pal.Danger.copy(alpha = 0.3f))
            .clickable(onClick = retry)
            .padding(horizontal = 16.dp, vertical = 8.dp)
    ) {
        Text(text, color = Pal.Text, fontSize = 13.sp, maxLines = 2)
    }
}

/** The mini player's toast: a line at the bottom for two seconds. */
@Composable
private fun ToastHost(vm: RemoteViewModel, modifier: Modifier) {
    var text by remember { mutableStateOf<String?>(null) }
    var shown by remember { mutableStateOf("") }
    LaunchedEffect(Unit) {
        vm.toasts.collect {
            shown = it
            text = it
        }
    }
    LaunchedEffect(text) {
        if (text != null) {
            delay(2200)
            text = null
        }
    }
    AnimatedVisibility(visible = text != null, enter = fadeIn(), exit = fadeOut(), modifier = modifier.padding(bottom = 24.dp, start = 24.dp, end = 24.dp)) {
        Box(
            Modifier
                .background(Pal.PanelHigh.copy(alpha = 0.97f), RoundedCornerShape(corner(10.dp)))
                .padding(horizontal = 18.dp, vertical = 12.dp)
        ) {
            Text(shown, color = Pal.Text, fontSize = 14.sp)
        }
    }
}


/** The mini player's sparkles: small points of light rising slowly and twinkling, in the accent and white. */
@Composable
private fun Sparkles(accent: Color, style: String) {
    // dots: small sparks rising; stars: tiny stars that stay in place and only twinkle; hexagons: soft eight-sided (octagons)
    // shapes (a lens' bokeh), drifting very slowly, each fading in and out in turn
    data class Spark(var x: Float, var y: Float, val speed: Float, val size: Float, val phase: Float, val white: Boolean, val rate: Float)
    val sparks = remember(style) {
        val r = java.util.Random(7)
        val count = when (style) { "stars" -> 90; "hexagons" -> 30; else -> 34 }
        List(count) {
            when (style) {
                "stars" -> Spark(r.nextFloat(), r.nextFloat(), 0f, 0.35f + r.nextFloat() * 0.7f, r.nextFloat() * 6.28f, r.nextFloat() < 0.7f, 0.6f + r.nextFloat() * 2.2f)
                "hexagons" -> Spark(r.nextFloat(), r.nextFloat(), 0.002f + r.nextFloat() * 0.006f, 14f + r.nextFloat() * 32f, r.nextFloat() * 6.28f, r.nextFloat() < 0.3f, 0.25f + r.nextFloat() * 0.45f)
                else -> Spark(r.nextFloat(), r.nextFloat(), 0.012f + r.nextFloat() * 0.03f, 1.2f + r.nextFloat() * 2.4f, r.nextFloat() * 6.28f, r.nextBoolean(), 1.7f)
            }
        }
    }
    var time by remember { androidx.compose.runtime.mutableFloatStateOf(0f) }
    LaunchedEffect(style) {
        var last = 0L
        while (true) {
            androidx.compose.runtime.withFrameNanos { now ->
                if (last != 0L) {
                    val dt = (now - last) / 1_000_000_000f
                    time += dt
                    for (s in sparks) {
                        if (s.speed == 0f) continue   // (the stars stay where they are)
                        s.y -= s.speed * dt
                        if (s.y < -0.1f) {
                            s.y = 1.1f
                            s.x = (s.x + 0.37f) % 1f
                        }
                    }
                }
                last = now
            }
        }
    }
    androidx.compose.foundation.Canvas(Modifier.fillMaxSize()) {
        val t = time
        for (s in sparks) {
            val wave = (kotlin.math.sin(t * s.rate + s.phase) + 1f) / 2f
            val center = androidx.compose.ui.geometry.Offset(s.x * size.width, s.y * size.height)
            when (style) {
                "stars" -> {
                    // a tiny point of light, brightening and dimming
                    val color = (if (s.white) Color.White else accent).copy(alpha = 0.1f + 0.75f * wave * wave)
                    drawCircle(color = color, radius = s.size * density, center = center)
                }
                "hexagons" -> {
                    val color = (if (s.white) Color.White else accent)
                    val alpha = 0.12f * wave * wave   // (fainter: there are more of them)
                    val radius = s.size * density
                    val hex = androidx.compose.ui.graphics.Path()
                    for (k in 0 until 8) {   // (octagons)
                        val a = (Math.PI / 8 + k * Math.PI / 4).toFloat()
                        val x = center.x + radius * kotlin.math.cos(a)
                        val y = center.y + radius * kotlin.math.sin(a)
                        if (k == 0) hex.moveTo(x, y) else hex.lineTo(x, y)
                    }
                    hex.close()
                    drawPath(hex, color.copy(alpha = alpha))
                    drawPath(hex, color.copy(alpha = alpha * 1.6f), style = androidx.compose.ui.graphics.drawscope.Stroke(width = 1.2f * density))
                }
                else -> {
                    val twinkle = 0.35f + 0.65f * wave
                    drawCircle(color = (if (s.white) Color.White else accent).copy(alpha = 0.55f * twinkle), radius = s.size * density, center = center)
                }
            }
        }
    }
}


/** The menus' card: the cover's darkest color (Settings › Look), else the app's panel; see-through either way. */
@Composable
private fun menuColor(vm: RemoteViewModel): Color {
    val colors by vm.albumColors.collectAsStateWithLifecycle()
    val album = colors?.gradient?.firstOrNull()
    return if (vm.prefs.menuAlbumColor && album != null) album.copy(alpha = 0.86f) else Pal.Panel.copy(alpha = 0.78f)
}

/**
 * With menus from below: the page drawn as it is, then again blurred where the panel is, the blur fading out above the
 * panel's top edge (no dark band: only the cover's color when "Panel in the cover's colors" is on; phones before Android 12,
 * which can't blur, get a light darkening instead). How far the panel is up is read while drawing.
 */
@Composable
private fun Modifier.sheetBlur(upState: androidx.compose.runtime.State<Float>, tint: Color?): Modifier {
    val page = androidx.compose.ui.graphics.rememberGraphicsLayer()
    val blurred = androidx.compose.ui.graphics.rememberGraphicsLayer()
    val masked = androidx.compose.ui.graphics.rememberGraphicsLayer()
    return this.drawWithContent {
        val up = upState.value
        if (up <= 0.001f) {
            drawContent()
            return@drawWithContent
        }
        page.record { this@drawWithContent.drawContent() }
        drawLayer(page)
        val panel = MenuShade.SheetHeight.toPx() * up
        val fade = MenuShade.SheetFade.toPx()
        val top = (size.height - panel - fade).coerceAtLeast(0f)
        val solid = (size.height - panel).coerceAtLeast(0f)
        val canBlur = Build.VERSION.SDK_INT >= Build.VERSION_CODES.S
        if (canBlur) {
            val r = 24.dp.toPx() * up.coerceIn(0f, 1f)
            blurred.renderEffect = androidx.compose.ui.graphics.BlurEffect(r.coerceAtLeast(0.5f), r.coerceAtLeast(0.5f), androidx.compose.ui.graphics.TileMode.Clamp)
            blurred.record { drawLayer(page) }
            masked.compositingStrategy = androidx.compose.ui.graphics.layer.CompositingStrategy.Offscreen
            masked.record {
                drawLayer(blurred)
                drawRect(
                    Brush.verticalGradient(0f to Color.Transparent, 1f to Color.Black, startY = top, endY = solid),
                    blendMode = androidx.compose.ui.graphics.BlendMode.DstIn,
                )
            }
            drawLayer(masked)
        }
        // darker behind the panel (fading in with the blur), or the cover's dark color
        val shade = when {
            tint != null -> tint.copy(alpha = 0.6f * up)
            else -> Pal.Shade.copy(alpha = 0.58f * up)
        }
        if (shade != null) {
            drawRect(Brush.verticalGradient(0f to Color.Transparent, 1f to shade, startY = top, endY = solid), topLeft = androidx.compose.ui.geometry.Offset(0f, top), size = androidx.compose.ui.geometry.Size(size.width, solid - top))
            drawRect(shade, topLeft = androidx.compose.ui.geometry.Offset(0f, solid), size = androidx.compose.ui.geometry.Size(size.width, size.height - solid))
        }
    }
}

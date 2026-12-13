package com.htpcplayer.remote.ui.screens

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.Download
import androidx.compose.material.icons.rounded.Info
import androidx.compose.material.icons.rounded.KeyboardArrowDown
import androidx.compose.material.icons.rounded.KeyboardArrowUp
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material.icons.rounded.Menu
import androidx.compose.material.icons.rounded.Palette
import androidx.compose.material.icons.rounded.PlayCircle
import androidx.compose.material.icons.rounded.Subtitles
import androidx.compose.material.icons.rounded.TextFields
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material3.AlertDialog
import com.htpcplayer.remote.ui.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.ui.corner
import com.htpcplayer.remote.ui.FontChoices
import com.htpcplayer.remote.ui.LineDivider
import com.htpcplayer.remote.ui.LocalAccent
import com.htpcplayer.remote.ui.LocalTitleFont
import com.htpcplayer.remote.ui.Page
import com.htpcplayer.remote.ui.PageFrame
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteMenu
import com.htpcplayer.remote.ui.RemoteMenuItem
import com.htpcplayer.remote.ui.RemoteViewModel
import com.htpcplayer.remote.ui.SettingItem
import com.htpcplayer.remote.ui.SettingSwitch
import com.htpcplayer.remote.ui.fontFamilyOf
import kotlin.math.roundToInt

/** A group of settings: its page's id, icon, name and what it holds. */
private data class Section(val id: String, val icon: ImageVector, val title: Int, val help: Int)

private val Sections = listOf(
    Section("general", Icons.Rounded.Tune, R.string.set_general, R.string.sec_general_help),
    Section("look", Icons.Rounded.Palette, R.string.set_look, R.string.sec_look_help),
    Section("text", Icons.Rounded.TextFields, R.string.set_text, R.string.sec_text_help),
    Section("menu", Icons.Rounded.Menu, R.string.set_menu, R.string.sec_menu_help),
    Section("nowplaying", Icons.Rounded.PlayCircle, R.string.now_playing, R.string.sec_nowplaying_help),
    Section("library", Icons.Rounded.LibraryMusic, R.string.library, R.string.sec_library_help),
    Section("lyrics", Icons.Rounded.Subtitles, R.string.lyrics, R.string.sec_lyrics_help),
    Section("downloads", Icons.Rounded.Download, R.string.downloads, R.string.sec_downloads_help),
    Section("computer", Icons.Rounded.Computer, R.string.set_computer, R.string.sec_computer_help),
    Section("about", Icons.Rounded.Info, R.string.set_about, R.string.set_about_help),
)

/** The settings: their groups, like the PC's (each opens its own page). */
@Composable
fun SettingsScreen(vm: RemoteViewModel) {
    val accent = LocalAccent.current
    PageFrame(stringResource(R.string.settings), vm) {
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
            for (s in Sections) {
                Row(
                    Modifier
                        .fillMaxWidth()
                        .clickable { vm.go(Page.SettingsSection(s.id)) }
                        .padding(horizontal = 18.dp, vertical = 13.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    if (vm.prefs.settingsIcons) {
                        Icon(s.icon, null, tint = com.htpcplayer.remote.ui.LocalDecor.current, modifier = Modifier.size(24.dp))
                        Spacer(Modifier.width(18.dp))
                    }
                    Column(Modifier.weight(1f)) {
                        Text(stringResource(s.title), color = Pal.Text, fontSize = 17.sp, fontFamily = LocalTitleFont.current)
                        Text(stringResource(s.help), color = Pal.Dim, fontSize = 13.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    }
                }
            }
            Spacer(Modifier.height(24.dp))
        }
    }
}

/** One group of settings. Each setting says what it does under its name. */
@Composable
fun SettingsSectionScreen(vm: RemoteViewModel, id: String) {
    val changes by vm.prefs.changes.collectAsStateWithLifecycle()
    val section = Sections.firstOrNull { it.id == id } ?: Sections.first()
    var confirmForget by remember { mutableStateOf(false) }
    var renaming by remember { mutableStateOf<String?>(null) }

    // (every change of a setting draws the page again: "changes" is read here)
    if (changes < 0) return

    PageFrame(stringResource(section.title), vm) {
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
            when (id) {
                "computer" -> ComputerSettings(vm) { confirmForget = true }
                "general" -> GeneralSettings(vm)
                "menu" -> MenuSettings(vm)
                "look" -> LookSettings(vm)
                "text" -> TextSettings(vm)
                "nowplaying" -> NowPlayingSettings(vm)
                "library" -> LibrarySettings(vm)
                "lyrics" -> LyricsSettings(vm)
                "downloads" -> DownloadSettings(vm) { renaming = it }
                else -> AboutSettings(vm)
            }
            Spacer(Modifier.height(30.dp))
        }
    }

    if (confirmForget) {
        AlertDialog(
            onDismissRequest = { confirmForget = false },
            title = { Text(stringResource(R.string.set_forget)) },
            text = { Text(stringResource(R.string.set_forget_confirm)) },
            confirmButton = {
                TextButton(onClick = {
                    confirmForget = false
                    vm.unpair()
                }) { Text(stringResource(R.string.set_forget_yes), color = Pal.Danger) }
            },
            dismissButton = { TextButton(onClick = { confirmForget = false }) { Text(stringResource(R.string.cancel), color = Pal.Secondary) } },
            containerColor = Pal.Panel,
            titleContentColor = Pal.Text,
            textContentColor = Pal.Secondary,
            shape = RoundedCornerShape(corner(12.dp)),
        )
    }

    val c = renaming
    if (c != null) RenameFolderDialog(vm, c) { renaming = null }
}

// ================================================================ the groups

@Composable
private fun ComputerSettings(vm: RemoteViewModel, forget: () -> Unit) {
    val player by vm.player.collectAsStateWithLifecycle()
    val p = vm.prefs
    SettingItem(
        p.pcName.ifEmpty { p.host },
        stringResource(R.string.set_computer_help, p.host + ":" + p.port, player.engine.ifEmpty { "—" }),
        onClick = { vm.connect() },
    )
    SettingItem(stringResource(R.string.set_forget), stringResource(R.string.set_forget_help), danger = true, onClick = forget)
}

@Composable
private fun GeneralSettings(vm: RemoteViewModel) {
    val p = vm.prefs
    val context = LocalContext.current
    var naming by remember { mutableStateOf(false) }
    SettingChoice(
        stringResource(R.string.set_language), stringResource(R.string.set_language_help),
        listOf("" to stringResource(R.string.opt_phone_language), "en" to "English", "pt-BR" to "Português (Brasil)", "es" to "Español"),
        p.language,
    ) {
        p.language = it
        (context as? android.app.Activity)?.recreate()   // the pages again, in the new language
    }
    SettingChoice(
        stringResource(R.string.set_start_page), stringResource(R.string.set_start_page_help),
        listOf("nowplaying" to stringResource(R.string.now_playing), "menu" to stringResource(R.string.menu)),
        p.startPage,
    ) { p.startPage = it }
    SettingSwitch(stringResource(R.string.set_splash), stringResource(R.string.set_splash_help), p.splash) { p.splash = it }
    SettingItem(stringResource(R.string.set_app_name), stringResource(R.string.set_app_name_help), p.appName) { naming = true }
    SettingSwitch(stringResource(R.string.set_animations), stringResource(R.string.set_animations_help), p.animations) { p.animations = it }
    SettingSwitch(stringResource(R.string.set_hide_bars), stringResource(R.string.set_hide_bars_help), p.hideBars) { p.hideBars = it }
    if (naming) TextDialog(stringResource(R.string.set_app_name), p.appName, { naming = false }) { p.appName = it }
}

@Composable
private fun MenuSettings(vm: RemoteViewModel) {
    val p = vm.prefs
    SettingChoice(
        stringResource(R.string.set_menu_header), stringResource(R.string.set_menu_header_help),
        listOf(
            "menu" to stringResource(R.string.menu),
            "name" to stringResource(R.string.opt_app_name),
            "htpc" to stringResource(R.string.header_htpc),
            "music" to stringResource(R.string.header_music),
            "none" to stringResource(R.string.opt_none),
        ),
        p.menuHeader,
    ) { p.menuHeader = it }
    if (p.menuHeader != "none") {
        SettingSwitch(stringResource(R.string.set_menu_header_bold), "", p.menuHeaderBold) { p.menuHeaderBold = it }
    }
    SettingSwitch(stringResource(R.string.set_menu_footer), stringResource(R.string.set_menu_footer_help), p.menuFooter) { p.menuFooter = it }
    SettingSwitch(stringResource(R.string.set_menu_song), stringResource(R.string.set_menu_song_help), p.menuNowPlaying) { p.menuNowPlaying = it }
    SettingSwitch(stringResource(R.string.set_menu_icons), stringResource(R.string.set_menu_icons_help), p.menuIcons) { p.menuIcons = it }
    LineDivider()
    Text(stringResource(R.string.set_menu_items_help), color = Pal.Dim, fontSize = 13.sp, modifier = Modifier.padding(horizontal = 18.dp, vertical = 6.dp))
    val order = p.menuOrder
    val hidden = p.menuHidden
    val accent = LocalAccent.current
    order.forEachIndexed { i, item ->
        Row(Modifier.fillMaxWidth().padding(start = 18.dp, end = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(menuItemName(item), color = if (item in hidden) Pal.Dim else Pal.Text, fontSize = 16.sp, modifier = Modifier.weight(1f))
            IconButton(onClick = { p.menuOrder = order.toMutableList().apply { add(i - 1, removeAt(i)) } }, enabled = i > 0) {
                Icon(Icons.Rounded.KeyboardArrowUp, stringResource(R.string.move_up), tint = if (i > 0) Pal.Secondary else Pal.Line)
            }
            IconButton(onClick = { p.menuOrder = order.toMutableList().apply { add(i + 1, removeAt(i)) } }, enabled = i < order.lastIndex) {
                Icon(Icons.Rounded.KeyboardArrowDown, stringResource(R.string.move_down), tint = if (i < order.lastIndex) Pal.Secondary else Pal.Line)
            }
            Switch(
                checked = item !in hidden,
                onCheckedChange = { on -> p.menuHidden = if (on) hidden - item else hidden + item },
                enabled = item != "settings",   // the way back to the settings stays
                colors = SwitchDefaults.colors(checkedTrackColor = accent, checkedThumbColor = Color.White),
            )
        }
    }
}

@Composable
fun menuItemName(item: String): String = stringResource(
    when (item) {
        "nowplaying" -> R.string.now_playing
        "library" -> R.string.library
        "queue" -> R.string.queue
        "playlists" -> R.string.playlists
        "lyrics" -> R.string.lyrics
        "videos" -> R.string.videos
        "watch" -> R.string.watch
        "downloads" -> R.string.downloads
        else -> R.string.settings
    }
)

@Composable
private fun LookSettings(vm: RemoteViewModel) {
    val p = vm.prefs
    val accent = LocalAccent.current
    SettingChoice(
        stringResource(R.string.set_accent), stringResource(R.string.set_accent_help),
        listOf(
            "pc" to stringResource(R.string.opt_pc_theme),
            "album" to stringResource(R.string.opt_album_cover),
            "category" to stringResource(R.string.opt_category),
        ),
        p.accentSource,
    ) {
        p.accentSource = it
        vm.refreshTheme()
    }
    SettingChoice(
        stringResource(R.string.set_background), stringResource(R.string.set_background_help),
        listOf(
            "pc" to stringResource(R.string.opt_as_pc),
            "cover" to stringResource(R.string.opt_cover_blurred),
            "colors" to stringResource(R.string.opt_album_colors),
            "artist" to stringResource(R.string.opt_artist_photo),
            "none" to stringResource(R.string.opt_none),
        ),
        p.background,
    ) { p.background = it }
    SettingSwitch(stringResource(R.string.set_dim_pc), stringResource(R.string.set_dim_pc_help), p.backgroundDim < 0f) {
        p.backgroundDim = if (it) -1f else 0.55f
    }
    // darkness (moving it stops following the PC's) and blur
    val theme by vm.pcTheme.collectAsStateWithLifecycle()
    val dimShown = if (p.backgroundDim < 0f) theme?.miniDim ?: 0.55f else p.backgroundDim
    SliderSetting(stringResource(R.string.set_dim), "${(dimShown * 100).roundToInt()}%", dimShown, 0f..0.9f) {
        p.backgroundDim = (it * 20).roundToInt() / 20f
    }
    SliderSetting(stringResource(R.string.set_blur), "${p.backgroundBlur.roundToInt()}", p.backgroundBlur, 0f..60f) {
        p.backgroundBlur = it.roundToInt().toFloat()
    }
    SettingChoice(
        stringResource(R.string.set_theme), stringResource(R.string.set_theme_help),
        listOf(
            "dark" to stringResource(R.string.opt_dark),
            "light" to stringResource(R.string.opt_light),
            "system" to stringResource(R.string.opt_system),
        ),
        p.theme,
    ) { p.theme = it }
    SettingChoice(
        stringResource(R.string.set_layout), stringResource(R.string.set_layout_help),
        listOf(
            "mini" to stringResource(R.string.opt_layout_mini),
        ),
        p.layout,
    ) { p.layout = it }
    SettingChoice(
        stringResource(R.string.set_icons), stringResource(R.string.set_icons_help),
        listOf(
            "rounded" to stringResource(R.string.opt_rounded),
            "outlined" to stringResource(R.string.opt_outlined),
            "filled" to stringResource(R.string.opt_filled),
            "sharp" to stringResource(R.string.opt_sharp),
            "twotone" to stringResource(R.string.opt_twotone),
        ),
        p.iconTheme,
    ) { p.iconTheme = it }
    SettingChoice(
        stringResource(R.string.set_corners), stringResource(R.string.set_corners_help),
        listOf(
            "rounded" to stringResource(R.string.opt_rounded),
            "slight" to stringResource(R.string.opt_slight),
            "square" to stringResource(R.string.opt_square),
        ),
        p.corners,
    ) { p.corners = it }
    SettingSwitch(stringResource(R.string.set_white_decor), stringResource(R.string.set_white_decor_help), p.whiteDecor) { p.whiteDecor = it }
    SettingSwitch(stringResource(R.string.set_sparkles), stringResource(R.string.set_sparkles_help), p.sparkles) { p.sparkles = it }
    if (p.sparkles) {
        SettingChoice(
            stringResource(R.string.set_sparkle_style), "",
            listOf("dots" to stringResource(R.string.opt_dots), "stars" to stringResource(R.string.opt_stars), "hexagons" to stringResource(R.string.opt_hexagons)),
            p.sparkleStyle,
        ) { p.sparkleStyle = it }
    }
    SettingChoice(
        stringResource(R.string.set_motion), stringResource(R.string.set_motion_help),
        listOf(
            "off" to stringResource(R.string.opt_motion_off), "pulse" to stringResource(R.string.opt_motion_pulse),
            "wave" to stringResource(R.string.opt_motion_wave), "sweep" to stringResource(R.string.opt_motion_sweep),
        ),
        p.highlightMotion,
    ) { p.highlightMotion = it }
    SettingSwitch(stringResource(R.string.set_settings_icons), stringResource(R.string.set_settings_icons_help), p.settingsIcons) { p.settingsIcons = it }
    LineDivider()
    SettingsHeader(stringResource(R.string.set_menus))
    SettingChoice(
        stringResource(R.string.set_menu_style), stringResource(R.string.set_menu_style_help),
        listOf("center" to stringResource(R.string.opt_menu_center), "sheet" to stringResource(R.string.opt_menu_sheet)),
        p.menuStyle,
    ) { p.menuStyle = it }
    if (p.menuStyle == "sheet") {
        SettingSwitch(stringResource(R.string.set_menu_album_color), stringResource(R.string.set_menu_album_color_help), p.menuAlbumColor) { p.menuAlbumColor = it }
    }
}

@Composable
private fun TextSettings(vm: RemoteViewModel) {
    val p = vm.prefs
    val accent = LocalAccent.current
    FontChoice(stringResource(R.string.set_ui_font), stringResource(R.string.set_ui_font_help), p.uiFont) { p.uiFont = it }
    FontChoice(stringResource(R.string.set_title_font), stringResource(R.string.set_title_font_help), p.titleFont) { p.titleFont = it }
    Column(Modifier.padding(horizontal = 18.dp, vertical = 8.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(stringResource(R.string.set_text_size), color = Pal.Text, fontSize = 16.sp, modifier = Modifier.weight(1f))
            Text("${(p.textScale * 100).roundToInt()}%", color = accent, fontSize = 14.sp)
        }
        Text(stringResource(R.string.set_text_size_help), color = Pal.Dim, fontSize = 13.sp)
        Slider(
            value = p.textScale,
            onValueChange = { p.textScale = (it * 20).roundToInt() / 20f },
            valueRange = 0.85f..1.3f,
            colors = SliderDefaults.colors(thumbColor = accent, activeTrackColor = accent, inactiveTrackColor = Pal.Line),
        )
    }
    LineDivider()
    SettingsHeader(stringResource(R.string.set_caps))
    SettingSwitch(stringResource(R.string.set_caps_tabs), stringResource(R.string.set_caps_tabs_help), p.capsTabs) { p.capsTabs = it }
    SettingSwitch(stringResource(R.string.set_caps_menu), stringResource(R.string.set_caps_menu_help), p.capsMenu) { p.capsMenu = it }
    SettingSwitch(stringResource(R.string.set_caps_headers), stringResource(R.string.set_caps_headers_help), p.capsHeaders) { p.capsHeaders = it }
    SettingSwitch(stringResource(R.string.set_bold_headers), stringResource(R.string.set_bold_headers_help), p.headersBold) { p.headersBold = it }
}

@Composable
private fun NowPlayingSettings(vm: RemoteViewModel) {
    val p = vm.prefs
    SettingSwitch(stringResource(R.string.set_up_next), stringResource(R.string.set_up_next_help), p.showUpNext) { p.showUpNext = it }
    SettingSwitch(stringResource(R.string.set_snippet), stringResource(R.string.set_snippet_help), p.lyricSnippet) { p.lyricSnippet = it }
    SettingSwitch(stringResource(R.string.set_swipe), stringResource(R.string.set_swipe_help), p.swipeToSkip) { p.swipeToSkip = it }
    SettingSwitch(stringResource(R.string.set_cover_sides), stringResource(R.string.set_cover_sides_help), p.npCoverSides) { p.npCoverSides = it }
    SettingSwitch(stringResource(R.string.set_year_only), stringResource(R.string.set_year_only_help), p.npYearOnly) { p.npYearOnly = it }
    SettingSwitch(stringResource(R.string.set_heart_double), stringResource(R.string.set_heart_double_help), p.heartDoubleTap) { p.heartDoubleTap = it }
    SettingSwitch(stringResource(R.string.set_np_rating), stringResource(R.string.set_np_rating_help), p.npRating) { p.npRating = it }
    SettingSwitch(stringResource(R.string.set_np_lyrics_button), stringResource(R.string.set_np_lyrics_button_help), p.npLyricsButton) { p.npLyricsButton = it }
    SettingChoice(
        stringResource(R.string.set_np_align), "",
        listOf("center" to stringResource(R.string.opt_center), "left" to stringResource(R.string.opt_left)),
        p.npAlign,
    ) { p.npAlign = it }
    val context = LocalContext.current
    SettingSwitch(stringResource(R.string.set_media_note), stringResource(R.string.set_media_note_help), p.mediaNotification) {
        p.mediaNotification = it
        if (it) com.htpcplayer.remote.media.MediaService.start(context) else com.htpcplayer.remote.media.MediaService.stop(context)
    }
    if (p.mediaNotification) {
        // Android keeps the icon of running controls in the status bar; the phone's own settings for these notifications
        // (make them silent, then "hide silent notifications in the status bar") are the way to hide it
        SettingItem(stringResource(R.string.set_status_icon), stringResource(R.string.set_status_icon_help)) {
            val intent = android.content.Intent(android.provider.Settings.ACTION_CHANNEL_NOTIFICATION_SETTINGS)
                .putExtra(android.provider.Settings.EXTRA_APP_PACKAGE, context.packageName)
                .putExtra(android.provider.Settings.EXTRA_CHANNEL_ID, com.htpcplayer.remote.RemoteApp.MEDIA_CHANNEL)
            runCatching { context.startActivity(intent) }
        }
    }
}

@Composable
private fun LibrarySettings(vm: RemoteViewModel) {
    val p = vm.prefs
    SettingSwitch(stringResource(R.string.set_colors), stringResource(R.string.set_colors_help), p.categoryColors) { p.categoryColors = it }
    SettingSwitch(stringResource(R.string.set_tab_colors), stringResource(R.string.set_tab_colors_help), p.categoryTabColors) { p.categoryTabColors = it }
    SettingSwitch(stringResource(R.string.set_library_swipe), stringResource(R.string.set_library_swipe_help), p.librarySwipe) { p.librarySwipe = it }
    SettingSwitch(stringResource(R.string.set_classical_periods), stringResource(R.string.set_classical_periods_help), p.classicalPeriods) { p.classicalPeriods = it }
    SettingChoice(
        stringResource(R.string.set_search_style), stringResource(R.string.set_search_style_help),
        listOf("translucent" to stringResource(R.string.opt_translucent), "transparent" to stringResource(R.string.opt_transparent)),
        p.searchStyle,
    ) { p.searchStyle = it }
    LineDivider()
    SettingsHeader(stringResource(R.string.set_lists))
    SettingChoice(
        stringResource(R.string.set_row_size), "",
        listOf("compact" to stringResource(R.string.opt_compact), "normal" to stringResource(R.string.opt_normal), "large" to stringResource(R.string.opt_large)),
        p.rowSize,
    ) { p.rowSize = it }
    SettingSwitch(stringResource(R.string.set_large_covers), stringResource(R.string.set_large_covers_help), p.largeCovers) { p.largeCovers = it }
    SettingSwitch(stringResource(R.string.set_list_covers), stringResource(R.string.set_list_covers_help), p.listCovers) { p.listCovers = it }
    SettingSwitch(stringResource(R.string.set_queue_covers), stringResource(R.string.set_queue_covers_help), p.queueCovers) { p.queueCovers = it }
    SettingChoice(
        stringResource(R.string.set_artist_shape), "",
        listOf("circle" to stringResource(R.string.opt_circle), "squircle" to stringResource(R.string.opt_squircle), "square" to stringResource(R.string.opt_square)),
        p.artistShape,
    ) { p.artistShape = it }
    LineDivider()
    SettingsHeader(stringResource(R.string.albums))
    SettingSwitch(stringResource(R.string.set_grid), stringResource(R.string.set_grid_help), p.albumGrid) { p.albumGrid = it }
    SettingSwitch(stringResource(R.string.set_album_kind), stringResource(R.string.set_album_kind_help), p.albumKind) { p.albumKind = it }
    SettingChoice(
        stringResource(R.string.set_grid_size), "",
        listOf("small" to stringResource(R.string.opt_small), "medium" to stringResource(R.string.opt_normal), "large" to stringResource(R.string.opt_large)),
        p.gridSize,
    ) { p.gridSize = it }
    SettingChoice(
        stringResource(R.string.set_grid_text), "",
        listOf("small" to stringResource(R.string.opt_small), "normal" to stringResource(R.string.opt_normal), "large" to stringResource(R.string.opt_large)),
        p.gridTextSize,
    ) { p.gridTextSize = it }
    SettingSwitch(stringResource(R.string.set_grid_bold), "", p.gridTitleBold) { p.gridTitleBold = it }
    SettingSwitch(stringResource(R.string.set_grid_artist), "", p.gridShowArtist) { p.gridShowArtist = it }
    SettingSwitch(stringResource(R.string.set_grid_year), "", p.gridShowYear) { p.gridShowYear = it }
    LineDivider()
    SettingsHeader(stringResource(R.string.set_pages))
    SettingSwitch(stringResource(R.string.set_page_title), stringResource(R.string.set_page_title_help), p.pageTitleBar) { p.pageTitleBar = it }
    SettingSwitch(stringResource(R.string.set_page_details), stringResource(R.string.set_page_details_help), p.pageDetails) { p.pageDetails = it }
    SettingSwitch(stringResource(R.string.set_page_cards), stringResource(R.string.set_page_cards_help), p.pageButtonCards) { p.pageButtonCards = it }
    LineDivider()
    SettingItem(stringResource(R.string.set_reload), stringResource(R.string.set_reload_help)) { vm.refreshLibrary(force = true) }
}

@Composable
private fun LyricsSettings(vm: RemoteViewModel) {
    val p = vm.prefs
    val colors by vm.albumColors.collectAsStateWithLifecycle()
    val accent = LocalAccent.current
    val highlight = when (p.lyricsHighlight) {
        "album" -> colors?.vivid ?: accent
        "white" -> Pal.Text
        else -> accent
    }
    val font = remember(p.lyricsFont) { fontFamilyOf(p.lyricsFont) }
    val align = if (p.lyricsAlign == "center") TextAlign.Center else TextAlign.Start
    Column(Modifier.padding(horizontal = 18.dp, vertical = 10.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(stringResource(R.string.set_lyrics_size), color = Pal.Text, fontSize = 16.sp, modifier = Modifier.weight(1f))
            Text("${p.lyricsSize.roundToInt()}", color = accent, fontSize = 14.sp)
        }
        Text(stringResource(R.string.set_lyrics_size_help), color = Pal.Dim, fontSize = 13.sp)
        Slider(
            value = p.lyricsSize,
            onValueChange = { p.lyricsSize = it.roundToInt().toFloat() },
            valueRange = 16f..48f,
            colors = SliderDefaults.colors(thumbColor = accent, activeTrackColor = accent, inactiveTrackColor = Pal.Line),
        )
        // a sample, in the style chosen
        Text(
            stringResource(R.string.set_lyrics_sample),
            style = TextStyle(
                color = highlight,
                fontSize = p.lyricsSize.sp,
                lineHeight = (p.lyricsSize * 1.25f).sp,
                fontWeight = FontWeight.Bold,
                fontFamily = font,
                // italic drawn slanted (the same on every line, whatever the font has)
                        textGeometricTransform = if (p.lyricsItalic) androidx.compose.ui.text.style.TextGeometricTransform(skewX = -0.22f) else null,
                textAlign = align,
                shadow = if (p.lyricsGlow) Shadow(highlight.copy(alpha = 0.75f), blurRadius = p.lyricsSize * 0.9f) else null,
            ),
            modifier = Modifier.fillMaxWidth(),
        )
        Text(
            stringResource(R.string.set_lyrics_sample_next),
            style = TextStyle(
                color = Pal.Secondary.copy(alpha = if (p.lyricsFade) 0.84f else 1f),
                fontSize = p.lyricsSize.sp,
                fontFamily = font,
                textAlign = align,
            ),
            modifier = Modifier.fillMaxWidth(),
        )
    }
    FontChoice(stringResource(R.string.set_lyrics_font), "", p.lyricsFont) { p.lyricsFont = it }
    SettingChoice(
        stringResource(R.string.set_lyrics_highlight), stringResource(R.string.set_lyrics_highlight_help),
        listOf(
            "accent" to stringResource(R.string.opt_accent),
            "album" to stringResource(R.string.opt_album_cover),
            "white" to stringResource(R.string.opt_white),
        ),
        p.lyricsHighlight,
    ) { p.lyricsHighlight = it }
    SettingChoice(
        stringResource(R.string.set_lyrics_align), "",
        listOf("left" to stringResource(R.string.opt_left), "center" to stringResource(R.string.opt_center)),
        p.lyricsAlign,
    ) { p.lyricsAlign = it }
    SettingSwitch(stringResource(R.string.set_lyrics_three), stringResource(R.string.set_lyrics_three_help), p.lyricsThreeLines) { p.lyricsThreeLines = it }
    SettingSwitch(stringResource(R.string.set_lyrics_italic), stringResource(R.string.set_lyrics_italic_help), p.lyricsItalic) { p.lyricsItalic = it }
    SettingSwitch(stringResource(R.string.set_lyrics_fade), stringResource(R.string.set_lyrics_fade_help), p.lyricsFade) { p.lyricsFade = it }
    SettingSwitch(stringResource(R.string.set_lyrics_glow), stringResource(R.string.set_lyrics_glow_help), p.lyricsGlow) { p.lyricsGlow = it }
    SettingSwitch(stringResource(R.string.set_lyrics_grow), stringResource(R.string.set_lyrics_grow_help), p.lyricsGrow) { p.lyricsGrow = it }
    SettingSwitch(stringResource(R.string.set_screen_on), stringResource(R.string.set_screen_on_help), p.keepScreenOn) { p.keepScreenOn = it }
}

@Composable
private fun DownloadSettings(vm: RemoteViewModel, rename: (String) -> Unit) {
    val p = vm.prefs
    val pick = rememberFolderPicker(vm)
    SettingItem(stringResource(R.string.dl_folder), stringResource(R.string.dl_folder_help), folderName(vm), onClick = pick)
    SettingSwitch(stringResource(R.string.set_rename), stringResource(R.string.set_rename_help), p.renameCategoryFolders) { p.renameCategoryFolders = it }
    if (p.renameCategoryFolders) {
        for (c in listOf("modern", "classical", "soundtracks")) {
            SettingItem(stringResource(R.string.set_folder_for, categoryName(c)), "", p.folderName(c)) { rename(c) }
        }
    }
    SettingSwitch(stringResource(R.string.set_extras), stringResource(R.string.set_extras_help), p.downloadExtras) { p.downloadExtras = it }
    SettingSwitch(stringResource(R.string.set_skip), stringResource(R.string.set_skip_help), p.skipExisting) { p.skipExisting = it }
    SettingSwitch(stringResource(R.string.set_m3u), stringResource(R.string.set_m3u_help), p.playlistFiles) { p.playlistFiles = it }
}

@Composable
private fun AboutSettings(vm: RemoteViewModel) {
    val context = LocalContext.current
    val version = remember {
        runCatching { context.packageManager.getPackageInfo(context.packageName, 0).versionName }.getOrNull() ?: ""
    }
    SettingItem(stringResource(R.string.app_name), stringResource(R.string.set_about_help), version) { }
    SettingItem(stringResource(R.string.whats_new), stringResource(R.string.whats_new_help)) { vm.showWhatsNew() }
    SettingSwitch(stringResource(R.string.whats_new_auto), stringResource(R.string.whats_new_auto_help), vm.prefs.showWhatsNew) { vm.prefs.showWhatsNew = it }
}

// ================================================================ pieces

@Composable
private fun SettingsHeader(text: String) {
    Text(
        text.uppercase(),
        color = com.htpcplayer.remote.ui.LocalDecor.current,
        fontSize = 12.sp,
        fontWeight = FontWeight.SemiBold,
        letterSpacing = 1.2.sp,
        modifier = Modifier.padding(start = 18.dp, end = 18.dp, top = 18.dp, bottom = 4.dp),
    )
}

/** A short text to type (the app's name). */
@Composable
private fun TextDialog(title: String, value: String, close: () -> Unit, onSave: (String) -> Unit) {
    val accent = LocalAccent.current
    var text by remember { mutableStateOf(value) }
    AlertDialog(
        onDismissRequest = close,
        title = { Text(title) },
        text = {
            OutlinedTextField(
                value = text,
                onValueChange = { text = it.take(40) },
                singleLine = true,
                colors = OutlinedTextFieldDefaults.colors(
                    focusedBorderColor = accent,
                    cursorColor = accent,
                    focusedTextColor = Pal.Text,
                    unfocusedTextColor = Pal.Text,
                ),
            )
        },
        confirmButton = {
            TextButton(onClick = {
                if (text.isNotBlank()) onSave(text.trim())
                close()
            }) { Text(stringResource(R.string.save), color = accent) }
        },
        dismissButton = { TextButton(onClick = close) { Text(stringResource(R.string.cancel), color = Pal.Secondary) } },
        containerColor = Pal.Panel,
        titleContentColor = Pal.Text,
        textContentColor = Pal.Secondary,
        shape = RoundedCornerShape(corner(12.dp)),
    )
}

@Composable
private fun RenameFolderDialog(vm: RemoteViewModel, category: String, close: () -> Unit) {
    val p = vm.prefs
    val accent = LocalAccent.current
    var text by remember(category) { mutableStateOf(p.folderName(category)) }
    AlertDialog(
        onDismissRequest = close,
        title = { Text(stringResource(R.string.set_folder_for, categoryName(category))) },
        text = {
            Column {
                Text(stringResource(R.string.set_folder_hint), color = Pal.Dim, fontSize = 13.sp)
                Spacer(Modifier.height(10.dp))
                OutlinedTextField(
                    value = text,
                    onValueChange = { text = it.take(60) },
                    singleLine = true,
                    colors = OutlinedTextFieldDefaults.colors(
                        focusedBorderColor = accent,
                        cursorColor = accent,
                        focusedTextColor = Pal.Text,
                        unfocusedTextColor = Pal.Text,
                    ),
                )
            }
        },
        confirmButton = {
            TextButton(onClick = {
                if (text.isNotBlank()) p.setFolderName(category, text)
                close()
            }) { Text(stringResource(R.string.save), color = accent) }
        },
        dismissButton = { TextButton(onClick = close) { Text(stringResource(R.string.cancel), color = Pal.Secondary) } },
        containerColor = Pal.Panel,
        titleContentColor = Pal.Text,
        textContentColor = Pal.Secondary,
        shape = RoundedCornerShape(corner(12.dp)),
    )
}

/** A setting with a few choices: its value at the right, the choices in a menu (the chosen one checked). */
@Composable
fun SettingChoice(title: String, help: String, options: List<Pair<String, String>>, current: String, onPick: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    Box {
        SettingItem(title, help, options.firstOrNull { it.first == current }?.second ?: "") { open = true }
        RemoteMenu(open, { open = false }) {
            for ((value, label) in options) {
                RemoteMenuItem(label, checked = value == current) {
                    open = false
                    onPick(value)
                }
            }
        }
    }
}

/** A font setting: the choices each shown in its own font. */
@Composable
private fun FontChoice(title: String, help: String, current: String, onPick: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    val accent = LocalAccent.current
    Box {
        SettingItem(title, help, fontName(current)) { open = true }
        RemoteMenu(open, { open = false }) {
            for (name in FontChoices) {
                androidx.compose.material3.DropdownMenuItem(
                    text = {
                        Text(
                            fontName(name),
                            color = if (name == current) accent else Pal.Text,
                            fontFamily = fontFamilyOf(name),
                            fontSize = 17.sp,
                        )
                    },
                    onClick = {
                        open = false
                        onPick(name)
                    },
                )
            }
        }
    }
}

@Composable
private fun fontName(name: String): String = stringResource(
    when (name) {
        "condensed" -> R.string.font_condensed
        "light" -> R.string.font_light
        "medium" -> R.string.font_medium
        "serif" -> R.string.font_serif
        "mono" -> R.string.font_mono
        "casual" -> R.string.font_casual
        "cursive" -> R.string.font_cursive
        else -> R.string.font_default
    }
)


/** A setting with a slider: its name, its value at the right, the slider under it. */
@Composable
private fun SliderSetting(title: String, value: String, current: Float, range: ClosedFloatingPointRange<Float>, onChange: (Float) -> Unit) {
    val accent = LocalAccent.current
    Column(Modifier.padding(horizontal = 18.dp, vertical = 4.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(title, color = Pal.Text, fontSize = 16.sp, modifier = Modifier.weight(1f))
            Text(value, color = com.htpcplayer.remote.ui.LocalDecor.current, fontSize = 14.sp)
        }
        Slider(
            value = current.coerceIn(range.start, range.endInclusive),
            onValueChange = onChange,
            valueRange = range,
            colors = SliderDefaults.colors(thumbColor = accent, activeTrackColor = accent, inactiveTrackColor = Pal.Line),
        )
    }
}

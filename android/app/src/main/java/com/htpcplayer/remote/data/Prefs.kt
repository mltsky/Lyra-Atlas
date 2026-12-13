package com.htpcplayer.remote.data

import android.content.Context
import android.content.SharedPreferences
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** The remote's own settings, and the PC it is paired with. */
class Prefs(context: Context) {
    private val sp: SharedPreferences = context.getSharedPreferences("remote", Context.MODE_PRIVATE)

    /** Bumped on every change, so the screens read the settings again. */
    private val _changes = MutableStateFlow(0)
    val changes: StateFlow<Int> = _changes.asStateFlow()

    /**
     * Read by every setting: a screen that shows a setting is drawn again when it changes (the switches and choices move at
     * once), wherever it is read.
     */
    private val tick = androidx.compose.runtime.mutableIntStateOf(0)

    private inline fun <T> read(get: () -> T): T {
        tick.intValue
        return get()
    }

    private fun edit(block: SharedPreferences.Editor.() -> Unit) {
        sp.edit().apply(block).apply()
        tick.intValue = tick.intValue + 1
        _changes.value = _changes.value + 1
    }

    // ---- the paired PC
    var host: String
        get() = read { sp.getString("host", "") ?: "" }
        set(v) = edit { putString("host", v) }
    var port: Int
        get() = read { sp.getInt("port", 8977) }
        set(v) = edit { putInt("port", v) }
    var token: String
        get() = read { sp.getString("token", "") ?: "" }
        set(v) = edit { putString("token", v) }
    var pcName: String
        get() = read { sp.getString("pcName", "") ?: "" }
        set(v) = edit { putString("pcName", v) }

    val paired: Boolean get() = host.isNotEmpty() && token.isNotEmpty()

    fun pair(host: String, port: Int, token: String, name: String) = edit {
        putString("host", host)
        putInt("port", port)
        putString("token", token)
        putString("pcName", name)
    }

    fun forgetPc() = edit {
        remove("token")
        remove("pcName")
    }

    // ---- downloads
    /** The folder chosen for downloads (a Storage Access Framework tree), "" until one is chosen. */
    var downloadTree: String
        get() = read { sp.getString("downloadTree", "") ?: "" }
        set(v) = edit { putString("downloadTree", v) }
    /** The songs' lyrics files and the folders' pictures come along. */
    var downloadExtras: Boolean
        get() = read { sp.getBoolean("downloadExtras", true) }
        set(v) = edit { putBoolean("downloadExtras", v) }
    /** A file already on the phone with the same size is not downloaded again. */
    var skipExisting: Boolean
        get() = read { sp.getBoolean("skipExisting", true) }
        set(v) = edit { putBoolean("skipExisting", v) }
    /** A downloaded playlist also gets a .m3u8 file in "Playlists". */
    var playlistFiles: Boolean
        get() = read { sp.getBoolean("playlistFiles", true) }
        set(v) = edit { putBoolean("playlistFiles", v) }

    // ---- lyrics
    var lyricsSize: Float
        get() = read { sp.getFloat("lyricsSize", 26f) }
        set(v) = edit { putFloat("lyricsSize", v) }
    var keepScreenOn: Boolean
        get() = read { sp.getBoolean("keepScreenOn", true) }
        set(v) = edit { putBoolean("keepScreenOn", v) }
    var lyricsCoverBackground: Boolean
        get() = read { sp.getBoolean("lyricsCoverBackground", true) }
        set(v) = edit { putBoolean("lyricsCoverBackground", v) }

    // ---- look
    /** The category's color on its names and marks (like the PC's "Colored names by category"). */
    var categoryColors: Boolean
        get() = read { sp.getBoolean("categoryColors", true) }
        set(v) = edit { putBoolean("categoryColors", v) }
    /** Covers in large size (sharper, more data). */
    var largeCovers: Boolean
        get() = read { sp.getBoolean("largeCovers", false) }
        set(v) = edit { putBoolean("largeCovers", v) }
    /** Under each album: its genre (a soundtrack's medium: game, movie, show…) instead of its year and songs' count. */
    var albumKind: Boolean
        get() = read { sp.getBoolean("albumKind", false) }
        set(v) = edit { putBoolean("albumKind", v) }
    /** The albums tab as a grid of covers (else a list). */
    var albumGrid: Boolean
        get() = read { sp.getBoolean("albumGrid", true) }
        set(v) = edit { putBoolean("albumGrid", v) }
    /** Swiping the cover left or right skips the song. */
    var swipeToSkip: Boolean
        get() = read { sp.getBoolean("swipeToSkip", true) }
        set(v) = edit { putBoolean("swipeToSkip", v) }

    // ---- start, motion, the phone's bars
    /** The page the app opens on: "nowplaying" or "menu". */
    var startPage: String
        get() = read { sp.getString("startPage", "nowplaying") ?: "nowplaying" }
        set(v) = edit { putString("startPage", v) }
    /** Pages and menus fade in and out (like the mini player's). */
    var animations: Boolean
        get() = read { sp.getBoolean("animations", true) }
        set(v) = edit { putBoolean("animations", v) }
    /** The phone's status and navigation bars hidden (they come back with a swipe from the edge). */
    var hideBars: Boolean
        get() = read { sp.getBoolean("hideBars", false) }
        set(v) = edit { putBoolean("hideBars", v) }

    // ---- colors and background (like the mini player's)
    /** Where the accent comes from: "pc" (the PC's theme), "album" (the cover, pastel) or "category". */
    var accentSource: String
        get() = read { sp.getString("accentSource", "pc") ?: "pc" }
        set(v) = edit { putString("accentSource", v) }
    /** The background: "pc" (as the mini player's), "cover" (blurred), "colors" (the album's), "artist" (photo), "none". */
    var background: String
        get() = read { sp.getString("background", "pc") ?: "pc" }
        set(v) = edit { putString("background", v) }
    /** How dark the background is, 0 to 0.9 (-1: as the mini player's). */
    var backgroundDim: Float
        get() = read { sp.getFloat("backgroundDim", -1f) }
        set(v) = edit { putFloat("backgroundDim", v) }
    /** Now playing: the next song under the controls. */
    var showUpNext: Boolean
        get() = read { sp.getBoolean("showUpNext", true) }
        set(v) = edit { putBoolean("showUpNext", v) }
    /** Now playing: the line sung and the next one under the controls. */
    var lyricSnippet: Boolean
        get() = read { sp.getBoolean("lyricSnippet", true) }
        set(v) = edit { putBoolean("lyricSnippet", v) }

    // ---- the lyrics' style
    var lyricsItalic: Boolean
        get() = read { sp.getBoolean("lyricsItalic", false) }
        set(v) = edit { putBoolean("lyricsItalic", v) }
    /** The color of the line sung: "accent", "album" (the cover's) or "white". */
    var lyricsHighlight: String
        get() = read { sp.getString("lyricsHighlight", "accent") ?: "accent" }
        set(v) = edit { putString("lyricsHighlight", v) }
    /** Lines further from the one sung are fainter, and the list fades at its edges. */
    var lyricsFade: Boolean
        get() = read { sp.getBoolean("lyricsFade", true) }
        set(v) = edit { putBoolean("lyricsFade", v) }
    /** "left" or "center". */
    var lyricsAlign: String
        get() = read { sp.getString("lyricsAlign", "left") ?: "left" }
        set(v) = edit { putString("lyricsAlign", v) }
    /** The line sung glows softly in its color. */
    var lyricsGlow: Boolean
        get() = read { sp.getBoolean("lyricsGlow", true) }
        set(v) = edit { putBoolean("lyricsGlow", v) }
    /** The line sung a little larger. */
    var lyricsGrow: Boolean
        get() = read { sp.getBoolean("lyricsGrow", true) }
        set(v) = edit { putBoolean("lyricsGrow", v) }

    // ---- the downloads' first folder
    /** The category's folder gets the name below (the PC's may be in Portuguese: "Clássica" → "Classical"). */
    var renameCategoryFolders: Boolean
        get() = read { sp.getBoolean("renameCategoryFolders", true) }
        set(v) = edit { putBoolean("renameCategoryFolders", v) }

    fun folderName(category: String): String = read {
        sp.getString("folder_$category", null) ?: when (category) {
            "classical" -> "Classical"
            "soundtracks" -> "Soundtracks"
            else -> "Music"
        }
    }

    fun setFolderName(category: String, name: String) = edit { putString("folder_$category", name.trim()) }

    // ---- text: fonts, size, capitals
    /** The font of the text: default, condensed, light, medium, serif, mono, casual, cursive. */
    var uiFont: String
        get() = read { sp.getString("uiFont", "default") ?: "default" }
        set(v) = edit { putString("uiFont", v) }
    /** The font of the titles (pages, songs, the menu, the tabs). */
    var titleFont: String
        get() = read { sp.getString("titleFont", "default") ?: "default" }
        set(v) = edit { putString("titleFont", v) }
    /** The font of the lyrics. */
    var lyricsFont: String
        get() = read { sp.getString("lyricsFont", "default") ?: "default" }
        set(v) = edit { putString("lyricsFont", v) }
    /** All the text larger or smaller (0.85 to 1.3). */
    var textScale: Float
        get() = read { sp.getFloat("textScale", 1f) }
        set(v) = edit { putFloat("textScale", v) }
    var capsTabs: Boolean
        get() = read { sp.getBoolean("capsTabs", false) }
        set(v) = edit { putBoolean("capsTabs", v) }
    var capsMenu: Boolean
        get() = read { sp.getBoolean("capsMenu", false) }
        set(v) = edit { putBoolean("capsMenu", v) }
    var capsHeaders: Boolean
        get() = read { sp.getBoolean("capsHeaders", false) }
        set(v) = edit { putBoolean("capsHeaders", v) }

    // ---- the menu
    var menuIcons: Boolean
        get() = read { sp.getBoolean("menuIcons", true) }
        set(v) = edit { putBoolean("menuIcons", v) }
    /** The menu's entries in their order (Settings is always there). */
    var menuOrder: List<String>
        get() = read {
            val all = listOf("nowplaying", "library", "videos", "watch", "queue", "playlists", "lyrics", "downloads", "settings")
            val saved = (sp.getString("menuOrder", "") ?: "").split(',').filter { it in all }.toMutableList()
            // (an order saved before the Videos page: it goes right after the library; "Watch on the phone" after it)
            if (saved.isNotEmpty() && "videos" !in saved) saved.add(saved.indexOf("library") + 1, "videos")
            if (saved.isNotEmpty() && "watch" !in saved) saved.add(saved.indexOf("videos") + 1, "watch")
            (saved + all.filter { it !in saved }).distinct()
        }
        set(v) = edit { putString("menuOrder", v.joinToString(",")) }
    // ---- videos watched on the phone
    /** Where each video was left (ms), by its id. */
    fun videoResume(id: String): Long = sp.getLong("resume:$id", 0L)
    fun setVideoResume(id: String, ms: Long) {
        sp.edit().apply { if (ms > 0) putLong("resume:$id", ms) else remove("resume:$id") }.apply()
    }
    /** The converted video's lines (1080, 720, 480): when the phone can't play a file, or away from home. */
    var videoHeight: Int
        get() = read { sp.getInt("videoHeight", 720) }
        set(v) = edit { putInt("videoHeight", v) }
    /** Always converted (to save data away from home), not only when the phone can't play the file. */
    var videoAlwaysConvert: Boolean
        get() = read { sp.getBoolean("videoAlwaysConvert", false) }
        set(v) = edit { putBoolean("videoAlwaysConvert", v) }

    var menuHidden: Set<String>
        get() = read { (sp.getString("menuHidden", "") ?: "") }.split(',').filter { it.isNotEmpty() && it != "settings" }.toSet()
        set(v) = edit { putString("menuHidden", v.filter { it != "settings" }.joinToString(",")) }

    // ---- the library's colors
    /** The category labels (Modern, Classical, Soundtracks) each in its own color. */
    var categoryTabColors: Boolean
        get() = read { sp.getBoolean("categoryTabColors", true) }
        set(v) = edit { putBoolean("categoryTabColors", v) }

    // ---- more of the look (1.3)
    private fun str(key: String, def: String): String = read { sp.getString(key, def) ?: def }
    private fun flag(key: String, def: Boolean): Boolean = read { sp.getBoolean(key, def) }
    fun set(key: String, value: String) = edit { putString(key, value) }
    fun set(key: String, value: Boolean) = edit { putBoolean(key, value) }

    /** The search line: "translucent" (white, see-through) or "transparent". */
    var searchStyle: String get() = str("searchStyle", "translucent"); set(v) = set("searchStyle", v)
    /** The icons: rounded, outlined, filled, sharp, twotone. */
    /** The colors: "dark" (the mini player's), "light", or "system" (as the phone is set). */
    var theme: String get() = str("theme", "dark"); set(v) = set("theme", v)
    /**
     * The pages' layout. "mini": the one shared with the PC's mini player (the first, kept as its own theme). Others come
     * as the app's look is redesigned; each can be chosen here.
     */
    var layout: String get() = str("layout", "mini"); set(v) = set("layout", v)
    var iconTheme: String get() = str("iconTheme", "rounded"); set(v) = set("iconTheme", v)
    /** The rows of the lists: compact, normal, large. */
    var rowSize: String get() = str("rowSize", "normal"); set(v) = set("rowSize", v)
    /** The songs' covers in the lists. */
    var listCovers: Boolean get() = flag("listCovers", true); set(v) = set("listCovers", v)
    /** The albums' grid: small, medium, large covers. */
    var gridSize: String get() = str("gridSize", "medium"); set(v) = set("gridSize", v)
    /** The artists' pictures: circle, squircle, square. */
    var artistShape: String get() = str("artistShape", "squircle"); set(v) = set("artistShape", v)
    /** The corners: rounded, slight, square. */
    var corners: String get() = str("corners", "rounded"); set(v) = set("corners", v)
    /** The sparkles floating over the background (as the mini player's). */
    var sparkles: Boolean get() = flag("sparkles", false); set(v) = set("sparkles", v)
    /** The pages' titles in bold. */
    var headersBold: Boolean get() = flag("headersBold", true); set(v) = set("headersBold", v)
    var settingsIcons: Boolean get() = flag("settingsIcons", true); set(v) = set("settingsIcons", v)
    /** The menu's title: "menu", "htpc" (Lyra Remote) or "music" (Lyra & Atlas). */
    var menuHeader: String get() = str("menuHeader", "menu"); set(v) = set("menuHeader", v)
    /** The song playing at the top of the menu. */
    var menuNowPlaying: Boolean get() = flag("menuNowPlaying", true); set(v) = set("menuNowPlaying", v)

    // Now playing
    /** Under the artist only the year; a tap shows the album and the rest in a window. */
    var npYearOnly: Boolean get() = flag("npYearOnly", false); set(v) = set("npYearOnly", v)
    var npLyricsButton: Boolean get() = flag("npLyricsButton", true); set(v) = set("npLyricsButton", v)
    var npRating: Boolean get() = flag("npRating", true); set(v) = set("npRating", v)
    /** The song's title and artist: "center" or "left". */
    var npAlign: String get() = str("npAlign", "center"); set(v) = set("npAlign", v)

    // album and artist pages
    var pageButtonCards: Boolean get() = flag("pageButtonCards", true); set(v) = set("pageButtonCards", v)
    /** The album's or artist's name in the bar at the top of its page. */
    var pageTitleBar: Boolean get() = flag("pageTitleBar", true); set(v) = set("pageTitleBar", v)
    /** The line under the name (year, songs, type). */
    var pageDetails: Boolean get() = flag("pageDetails", true); set(v) = set("pageDetails", v)

    // the albums' grid text
    var gridTitleBold: Boolean get() = flag("gridTitleBold", false); set(v) = set("gridTitleBold", v)
    var gridShowArtist: Boolean get() = flag("gridShowArtist", true); set(v) = set("gridShowArtist", v)
    var gridShowYear: Boolean get() = flag("gridShowYear", true); set(v) = set("gridShowYear", v)
    /** small, normal, large. */
    var gridTextSize: String get() = str("gridTextSize", "normal"); set(v) = set("gridTextSize", v)

    /** The app's language: "" (the phone's), "en", "pt-BR", "es". */
    var language: String get() = str("language", ""); set(v) = set("language", v)
    /** The controls in a notification and on the lock screen. */
    var mediaNotification: Boolean get() = flag("mediaNotification", true); set(v) = set("mediaNotification", v)

    // (1.4)
    /** Icons and the texts that aren't a mark (titles of groups, values, labels) in white, not in the accent. */
    var whiteDecor: Boolean get() = flag("whiteDecor", false); set(v) = set("whiteDecor", v)
    /** Now playing: the covers before and after at the sides (they slide in with the swipe). */
    var npCoverSides: Boolean get() = flag("npCoverSides", true); set(v) = set("npCoverSides", v)
    /** The covers in the queue (apart from the library's lists). */
    var queueCovers: Boolean get() = flag("queueCovers", true); set(v) = set("queueCovers", v)
    /** The sparkles: "dots" or "stars". */
    var sparkleStyle: String get() = str("sparkleStyle", "dots"); set(v) = set("sparkleStyle", v)
    /** How the marks of what is chosen or playing move: off, pulse, wave, sweep (as the TV mode's). */
    var highlightMotion: String get() = str("highlightMotion", "pulse"); set(v) = set("highlightMotion", v)
    /** The menu's title in bold. */
    var menuHeaderBold: Boolean get() = flag("menuHeaderBold", true); set(v) = set("menuHeaderBold", v)

    // (1.5)
    /** The menus' card in the cover's dark colors (else the app's panel). */
    var menuAlbumColor: Boolean get() = flag("menuAlbumColor", false); set(v) = set("menuAlbumColor", v)
    /** The heart needs two taps (one tap does nothing but say so): no favorite by mistake. */
    var heartDoubleTap: Boolean get() = flag("heartDoubleTap", false); set(v) = set("heartDoubleTap", v)
    /** How blurred the background is, 0 to 60. */
    var backgroundBlur: Float get() = read { sp.getFloat("backgroundBlur", 30f) }; set(v) = edit { putFloat("backgroundBlur", v) }

    // (1.6)
    /** The menus: "center" (the choices in the middle, over the page blurred) or "sheet" (a panel sliding up from below). */
    var menuStyle: String get() = str("menuStyle", "center"); set(v) = set("menuStyle", v)
    /** Where the menu's title goes: "top" (the bar) or "bottom" (small, centered, at the foot of the menu). */
    var menuHeaderPlace: String get() = str("menuHeaderPlace", "top"); set(v) = set("menuHeaderPlace", v)
    /** The app's version beside the title at the foot of the menu. */
    var menuHeaderVersion: Boolean get() = flag("menuHeaderVersion", false); set(v) = set("menuHeaderVersion", v)

    // (2.2)
    /** The version last started ("" before 2.2): a newer one shows "What's new". */
    var lastSeenVersion: String get() = str("lastSeenVersion", ""); set(v) = set("lastSeenVersion", v)
    /** "What's new" by itself after an update. */
    var showWhatsNew: Boolean get() = flag("showWhatsNew", true); set(v) = set("showWhatsNew", v)
    /** The app's name (the menu's title, the opening screen). */
    var appName: String get() = str("appName", "Lyra Remote").let { if (it == "HTPC Remote") "Lyra Remote" else it }; set(v) = set("appName", v)
    /** The opening screen: the library's covers, darkened, with the app's name. */
    var splash: Boolean get() = flag("splash", true); set(v) = set("splash", v)
    /** Swiping sideways in the library changes the tab (then the category); from the left edge, the menu. */
    /** Classical's third tab: the periods (with their composers) instead of the works. */
    var classicalPeriods: Boolean get() = flag("classicalPeriods", false); set(v) = set("classicalPeriods", v)
    var librarySwipe: Boolean get() = flag("librarySwipe", true); set(v) = set("librarySwipe", v)

    // (1.7)
    /** The lyrics page: only three lines (the one before, the one sung, the next), large and centered. */
    var lyricsThreeLines: Boolean get() = flag("lyricsThreeLines", false); set(v) = set("lyricsThreeLines", v)
    /** The app's name and version, small, at the foot of the menu (apart from the menu's title). */
    var menuFooter: Boolean get() = flag("menuFooter", false); set(v) = set("menuFooter", v)
}

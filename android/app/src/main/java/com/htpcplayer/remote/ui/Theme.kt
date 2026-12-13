package com.htpcplayer.remote.ui

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.ui.unit.dp
import androidx.compose.ui.graphics.Color

/**
 * The app's colors, in its light or dark theme (Settings › Look › Theme). Dark: the mini player's (dark panel, light
 * text); light: white panels, dark text. The categories' colors are the same in both (a little deeper in the light one).
 */
object Pal {
    /** The light theme is in use (set from the setting, before the screens are drawn). */
    @Volatile var light: Boolean = false

    val Background get() = if (light) Color(0xFFF4F4F7) else Color(0xFF0E0F13)
    val Panel get() = if (light) Color(0xFFFFFFFF) else Color(0xFF17181D)
    val PanelHigh get() = if (light) Color(0xFFE9E9EE) else Color(0xFF202128)
    val Line get() = if (light) Color(0x1F000000) else Color(0x26FFFFFF)
    val Text get() = if (light) Color(0xFF16171C) else Color(0xFFF2F2F5)
    val Secondary get() = if (light) Color(0xFF4A4C56) else Color(0xFFB9BBC4)
    val Dim get() = if (light) Color(0xFF80828C) else Color(0xFF7C7E88)
    val Modern get() = if (light) Color(0xFF1C7FE0) else Color(0xFF3AA0FF)
    val Classical get() = if (light) Color(0xFFB57E1E) else Color(0xFFE0A84A)
    val Soundtracks get() = if (light) Color(0xFF7A5CE6) else Color(0xFFA68BFF)
    val Danger get() = if (light) Color(0xFFD64545) else Color(0xFFFF6B6B)
    /** What darkens or lightens a picture behind the pages (black in the dark theme, white in the light one). */
    val Shade get() = if (light) Color.White else Color.Black
}

/** The color of a category (the same as the PC's). */
fun categoryColor(category: String): Color = when (category) {
    "classical" -> Pal.Classical
    "soundtracks" -> Pal.Soundtracks
    else -> Pal.Modern
}

/** The accent of the page shown: the category's color where one is browsed, else blue. */
val LocalAccent = compositionLocalOf { Color(0xFF3AA0FF) }

@Composable
fun RemoteTheme(light: Boolean = false, content: @Composable () -> Unit) {
    Pal.light = light
    val scheme = if (light) androidx.compose.material3.lightColorScheme(
        primary = Pal.Modern,
        onPrimary = Color.White,
        secondary = Pal.Modern,
        background = Pal.Background,
        onBackground = Pal.Text,
        surface = Pal.Panel,
        onSurface = Pal.Text,
        surfaceVariant = Pal.PanelHigh,
        onSurfaceVariant = Pal.Secondary,
        surfaceContainer = Pal.Panel,
        surfaceContainerHigh = Pal.PanelHigh,
        outline = Pal.Line,
    ) else darkColorScheme(
        primary = Pal.Modern,
        onPrimary = Color.White,
        secondary = Pal.Modern,
        background = Pal.Background,
        onBackground = Pal.Text,
        surface = Pal.Panel,
        onSurface = Pal.Text,
        surfaceVariant = Pal.PanelHigh,
        onSurfaceVariant = Pal.Secondary,
        surfaceContainer = Pal.Panel,
        surfaceContainerHigh = Pal.PanelHigh,
        outline = Pal.Line,
    )
    // (the whole app drawn again when the theme changes: every color is read from Pal)
    androidx.compose.runtime.key(light) {
        MaterialTheme(colorScheme = scheme, content = content)
    }
}

/** The light theme for this setting: "light", "dark", or "system" (the phone's own). */
@Composable
fun isLightTheme(setting: String): Boolean = when (setting) {
    "light" -> true
    "system" -> !androidx.compose.foundation.isSystemInDarkTheme()
    else -> false
}

/** A font by its setting's name (the phone's own fonts: nothing is downloaded). */
fun fontFamilyOf(name: String, bold: Boolean = false): androidx.compose.ui.text.font.FontFamily = when (name) {
    "condensed" -> phoneFont("sans-serif-condensed", bold)
    "light" -> phoneFont("sans-serif-light", bold)
    "medium" -> phoneFont("sans-serif-medium", bold)
    "serif" -> androidx.compose.ui.text.font.FontFamily.Serif
    "mono" -> androidx.compose.ui.text.font.FontFamily.Monospace
    "casual" -> phoneFont("casual", bold)
    "cursive" -> androidx.compose.ui.text.font.FontFamily.Cursive
    else -> androidx.compose.ui.text.font.FontFamily.Default
}

/**
 * One of the phone's fonts. A font made from a single Typeface ignores the weight asked of it (the menu's title stayed
 * thin when set to bold), so its bold is a Typeface of its own.
 */
private fun phoneFont(name: String, bold: Boolean): androidx.compose.ui.text.font.FontFamily {
    val base = android.graphics.Typeface.create(name, android.graphics.Typeface.NORMAL)
    return androidx.compose.ui.text.font.FontFamily(
        if (bold) android.graphics.Typeface.create(base, android.graphics.Typeface.BOLD) else base
    )
}

/** The titles' font in bold (headers set to bold). */
val LocalTitleFontBold = compositionLocalOf<androidx.compose.ui.text.font.FontFamily> { androidx.compose.ui.text.font.FontFamily.Default }

val FontChoices = listOf("default", "condensed", "light", "medium", "serif", "mono", "casual", "cursive")

/** The titles' font (pages, songs, the menu, the tabs). */
val LocalTitleFont = compositionLocalOf<androidx.compose.ui.text.font.FontFamily> { androidx.compose.ui.text.font.FontFamily.Default }

/** Which texts are in capitals (Settings › Text). */
data class Caps(val tabs: Boolean = false, val menu: Boolean = false, val headers: Boolean = false)

val LocalCaps = compositionLocalOf { Caps() }

/** Whether the page's bottom fades (the phone's buttons shown under it). */
val LocalBottomFade = compositionLocalOf { true }

// ================================================================ icons in the theme chosen

/** The icons' theme: rounded, outlined, filled, sharp or twotone (Settings › Look). */
val LocalIconTheme = compositionLocalOf { "rounded" }

private val themedIcons = java.util.concurrent.ConcurrentHashMap<String, androidx.compose.ui.graphics.vector.ImageVector>()

/**
 * The same icon in another theme: "Rounded.PlayArrow" → Icons.Outlined.PlayArrow. Each icon is a property in its own
 * class (PlayArrowKt), found once by its name; an icon a theme hasn't keeps its rounded look.
 */
fun themedIcon(base: androidx.compose.ui.graphics.vector.ImageVector, theme: String): androidx.compose.ui.graphics.vector.ImageVector {
    if (theme == "rounded") return base
    val parts = base.name.split('.')
    if (parts.size < 2) return base
    val mirrored = parts[0] == "AutoMirrored"
    val name = parts.last()
    val key = "$theme/${base.name}"
    themedIcons[key]?.let { return it }
    val found = runCatching {
        val (pkg, receiver) = when (theme) {
            "outlined" -> if (mirrored) "automirrored.outlined" to androidx.compose.material.icons.Icons.AutoMirrored.Outlined else "outlined" to androidx.compose.material.icons.Icons.Outlined
            "filled" -> if (mirrored) "automirrored.filled" to androidx.compose.material.icons.Icons.AutoMirrored.Filled else "filled" to androidx.compose.material.icons.Icons.Filled
            "sharp" -> if (mirrored) "automirrored.sharp" to androidx.compose.material.icons.Icons.AutoMirrored.Sharp else "sharp" to androidx.compose.material.icons.Icons.Sharp
            "twotone" -> if (mirrored) "automirrored.twotone" to androidx.compose.material.icons.Icons.AutoMirrored.TwoTone else "twotone" to androidx.compose.material.icons.Icons.TwoTone
            else -> return base
        }
        val holder = Class.forName("androidx.compose.material.icons.$pkg.${name}Kt")
        holder.getMethod("get$name", receiver.javaClass).invoke(null, receiver) as androidx.compose.ui.graphics.vector.ImageVector
    }.getOrNull() ?: base
    themedIcons[key] = found
    return found
}

/** The app's icon: material3's, in the theme chosen. */
@androidx.compose.runtime.Composable
fun Icon(
    imageVector: androidx.compose.ui.graphics.vector.ImageVector,
    contentDescription: String?,
    modifier: androidx.compose.ui.Modifier = androidx.compose.ui.Modifier,
    tint: Color = androidx.compose.material3.LocalContentColor.current,
) {
    androidx.compose.material3.Icon(themedIcon(imageVector, LocalIconTheme.current), contentDescription, modifier, tint)
}

// ================================================================ corners, rows

/** How round the corners are: 1 rounded, 0.4 slight, 0 square. */
val LocalCornerScale = compositionLocalOf { 1f }

/** A corner's radius in the style chosen. */
@androidx.compose.runtime.Composable
fun corner(radius: androidx.compose.ui.unit.Dp): androidx.compose.ui.unit.Dp = radius * LocalCornerScale.current

/** The lists' rows: their height, and whether they show the songs' covers. */
data class RowLook(val height: androidx.compose.ui.unit.Dp = 64.dp, val picture: androidx.compose.ui.unit.Dp = 48.dp, val covers: Boolean = true)

val LocalRowLook = compositionLocalOf { RowLook() }

/** The album's and artist's buttons on a dark card (or bare). */
val LocalPageButtonCards = compositionLocalOf { true }

/** The color of what isn't a mark: icons, groups' titles, values. The accent, or white (Settings › Look). */
val LocalDecor = compositionLocalOf { Color(0xFF3AA0FF) }

/** The menus' card: the app's panel, or the cover's dark color (Settings › Look). */
val LocalMenuColor = compositionLocalOf { Color(0xFF17181D).copy(alpha = 0.78f) }

/** How menus open: "center" (the choices in the middle, no card) or "sheet" (a panel sliding up from below). */
val LocalMenuStyle = compositionLocalOf { "center" }

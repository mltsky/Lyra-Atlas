package com.htpcplayer.remote.ui

import android.content.Context
import android.graphics.drawable.BitmapDrawable
import androidx.compose.ui.graphics.Color
import androidx.core.graphics.ColorUtils
import androidx.palette.graphics.Palette
import coil.imageLoader
import coil.request.ImageRequest
import coil.request.SuccessResult
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * A cover's colors: the accent (pastel, like the PC's "accent from the album"), a stronger one for the lyrics' line, and
 * three dark ones for the "colors" background.
 */
data class AlbumColors(val accent: Color, val vivid: Color, val gradient: List<Color>)

object AlbumColorReader {
    suspend fun read(context: Context, url: String): AlbumColors? = withContext(Dispatchers.Default) {
        runCatching {
            val request = ImageRequest.Builder(context).data(url).size(128).allowHardware(false).build()
            val result = context.imageLoader.execute(request) as? SuccessResult ?: return@runCatching null
            val bitmap = (result.drawable as? BitmapDrawable)?.bitmap ?: return@runCatching null
            val p = Palette.from(bitmap).maximumColorCount(16).generate()
            val dominant = p.dominantSwatch?.rgb ?: return@runCatching null
            val vivid = p.vibrantSwatch?.rgb ?: p.lightVibrantSwatch?.rgb ?: p.mutedSwatch?.rgb ?: dominant
            val darkA = p.darkVibrantSwatch?.rgb ?: p.darkMutedSwatch?.rgb ?: dominant
            val darkB = p.mutedSwatch?.rgb ?: dominant
            val darkC = p.darkMutedSwatch?.rgb ?: p.darkVibrantSwatch?.rgb ?: dominant
            AlbumColors(
                accent = pastel(vivid),
                vivid = bright(vivid),
                gradient = listOf(darken(darkA, 0.5f), darken(darkB, 0.35f), darken(darkC, 0.45f)),
            )
        }.getOrNull()
    }

    /** Lighter and softer (readable on the dark panel). */
    private fun pastel(argb: Int): Color {
        val hsl = FloatArray(3)
        ColorUtils.colorToHSL(argb, hsl)
        hsl[1] = hsl[1].coerceAtMost(0.6f)
        hsl[2] = hsl[2].coerceIn(0.68f, 0.8f)
        return Color(ColorUtils.HSLToColor(hsl))
    }

    /** Light enough to read, keeping its strength. */
    private fun bright(argb: Int): Color {
        val hsl = FloatArray(3)
        ColorUtils.colorToHSL(argb, hsl)
        hsl[2] = hsl[2].coerceIn(0.6f, 0.75f)
        return Color(ColorUtils.HSLToColor(hsl))
    }

    /** As the PC's ImageTools.Darken: toward black by this much (0.5: half as bright). */
    private fun darken(argb: Int, keep: Float): Color {
        val c = Color(argb)
        return Color(c.red * keep, c.green * keep, c.blue * keep, 1f)
    }
}

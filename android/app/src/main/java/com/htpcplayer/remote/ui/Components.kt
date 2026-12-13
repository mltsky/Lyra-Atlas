package com.htpcplayer.remote.ui

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.offset
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.ArrowBackIosNew
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Favorite
import androidx.compose.material.icons.rounded.Menu
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.IconButton
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.tween
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage
import com.htpcplayer.remote.R

/** A page: the title bar (back, title, the page's buttons, the menu) and what is under it. */
@Composable
fun PageFrame(
    title: String,
    vm: RemoteViewModel,
    showMenu: Boolean = true,
    fadeBottom: Boolean = true,
    header: Boolean = true,
    titleBold: Boolean? = null,
    actions: @Composable RowScope.() -> Unit = {},
    content: @Composable ColumnScope.() -> Unit,
) {
    val bold = titleBold ?: vm.prefs.headersBold
    Column(Modifier.fillMaxSize()) {
        // (no title bar at all: the menu, when its title is "none" or at the bottom)
        if (header) Row(
            Modifier
                .fillMaxWidth()
                .height(56.dp)
                .padding(horizontal = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (vm.stack.size > 1) {
                IconButton(onClick = { vm.back() }) {
                    Icon(Icons.Rounded.ArrowBackIosNew, stringResource(R.string.back), tint = Pal.Text, modifier = Modifier.size(20.dp))   // the arrow alone (no stem)
                }
            } else {
                Spacer(Modifier.width(12.dp))
            }
            Text(
                if (LocalCaps.current.headers) title.uppercase() else title,
                color = Pal.Text,
                fontSize = 20.sp,
                fontWeight = if (bold) FontWeight.Bold else FontWeight.Normal,
                fontFamily = if (bold) LocalTitleFontBold.current else LocalTitleFont.current,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f),
            )
            actions()
            // the menu's button; none when the menu is the first page (back goes there)
            if (showMenu && vm.prefs.startPage != "menu") {
                IconButton(onClick = { vm.go(Page.Menu) }) {
                    Icon(Icons.Rounded.Menu, stringResource(R.string.menu), tint = Pal.Text)
                }
            }
        }
        Column(
            Modifier
                .weight(1f)
                .fillMaxWidth()
                .fadeBottom(fadeBottom && LocalBottomFade.current),
            content = content,
        )
    }
}

/** A cover (or an artist's photo), with a note while it loads or when there is none. */
@Composable
fun Cover(model: String?, modifier: Modifier = Modifier, corner: Dp = 6.dp) {
    val shape = RoundedCornerShape(corner * LocalCornerScale.current)
    Box(
        modifier
            .clip(shape)
            .background(Pal.PanelHigh),
        contentAlignment = Alignment.Center,
    ) {
        Icon(Icons.Rounded.MusicNote, null, tint = Pal.Dim, modifier = Modifier.fillMaxSize(0.38f))
        if (!model.isNullOrEmpty()) {
            AsyncImage(
                model = model,
                contentDescription = null,
                contentScale = ContentScale.Crop,
                modifier = Modifier.matchParentSize(),
            )
        }
    }
}

/**
 * The mini player's tabs: names side by side, the chosen one underlined in its color. compact: small and centered, each as
 * wide as its name (the categories above the tabs). position: where the pages are while a finger moves them (1.5: half
 * way from the second tab to the third): the highlight and the underline follow it.
 */
@Composable
fun TabStrip(
    labels: List<String>,
    selected: Int,
    colors: List<Color>,
    onSelect: (Int) -> Unit,
    fontSize: Int = 16,
    compact: Boolean = false,
    position: (() -> Float)? = null,
) {
    // (read here, so only the tabs are drawn again while the pages move)
    val pos = (position?.invoke() ?: selected.toFloat()).coerceIn(0f, (labels.size - 1).coerceAtLeast(0).toFloat())
    androidx.compose.foundation.layout.BoxWithConstraints(Modifier.fillMaxWidth()) {
        Row(
            Modifier.fillMaxWidth().padding(horizontal = 8.dp),
            horizontalArrangement = if (compact) Arrangement.Center else Arrangement.Start,
        ) {
            labels.forEachIndexed { i, label ->
                val near = (1f - kotlin.math.abs(pos - i)).coerceIn(0f, 1f)
                val color = colors.getOrElse(i) { colors.first() }
                Column(
                    (if (compact) Modifier else Modifier.weight(1f))
                        .clickable { onSelect(i) }
                        .padding(top = if (compact) 4.dp else 8.dp, start = if (compact) 12.dp else 0.dp, end = if (compact) 12.dp else 0.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Text(
                        if (LocalCaps.current.tabs) label.uppercase() else label,
                        color = androidx.compose.ui.graphics.lerp(Pal.Dim, if (compact) color else Pal.Text, near),
                        fontSize = (if (compact) 13 else fontSize).sp,
                        fontFamily = LocalTitleFont.current,
                        fontWeight = if (near > 0.5f) FontWeight.SemiBold else FontWeight.Normal,
                        letterSpacing = if (compact) 0.4.sp else 0.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Spacer(Modifier.height(if (compact) 4.dp else 6.dp))
                    // compact: each name's own mark, coming and going with the pages; else one mark that slides (below)
                    Box(
                        Modifier
                            .then(if (compact) Modifier.width(22.dp) else Modifier.fillMaxWidth(0.62f))
                            .height(if (compact) 2.dp else 3.dp)
                            .background(if (compact) color.copy(alpha = color.alpha * near) else Color.Transparent)
                    )
                }
            }
        }
        if (!compact && labels.isNotEmpty()) {
            val each = (maxWidth - 16.dp) / labels.size
            val mark = each * 0.62f
            Box(
                Modifier
                    .align(Alignment.BottomStart)
                    .offset(x = 8.dp + each * pos + (each - mark) / 2)
                    .width(mark)
                    .height(3.dp)
                    .background(markBrush(colors.first(), vertical = false))
            )
        }
    }
}

data class MenuAction(val label: String, val icon: ImageVector, val action: () -> Unit)

@Composable
fun ActionsMenu(expanded: Boolean, onDismiss: () -> Unit, actions: List<MenuAction>) {
    RemoteMenu(expanded, onDismiss) {
        for (a in actions) {
            RemoteMenuItem(a.label, a.icon) {
                onDismiss()
                a.action()
            }
        }
    }
}

/** While a menu is open: the page behind it is blurred and darkened (RemoteRoot). */
object MenuShade {
    val open = androidx.compose.runtime.mutableIntStateOf(0)
    /** How far the bottom panel is up (0 to 1), when menus open from below: only that part of the page is blurred. */
    val sheet = androidx.compose.runtime.mutableFloatStateOf(0f)
    /** The bottom panel's height. */
    val SheetHeight = 340.dp
    /** How far the panel's blur fades out above it. */
    val SheetFade = 96.dp
}

/** A Popup covering the whole screen. */
private object FullScreen : androidx.compose.ui.window.PopupPositionProvider {
    override fun calculatePosition(
        anchorBounds: androidx.compose.ui.unit.IntRect,
        windowSize: androidx.compose.ui.unit.IntSize,
        layoutDirection: androidx.compose.ui.unit.LayoutDirection,
        popupContentSize: androidx.compose.ui.unit.IntSize,
    ) = androidx.compose.ui.unit.IntOffset.Zero
}

/**
 * A menu in the app's look. Two ways (Settings › Look › Menus): the choices in the middle of the screen with no card,
 * over the page blurred and darkened; or a panel of a fixed size sliding up from below, the page blurred only behind it,
 * the blur fading out at its top edge.
 */
@Composable
fun RemoteMenu(expanded: Boolean, onDismiss: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    val sheet = LocalMenuStyle.current == "sheet"
    val progress = remember { androidx.compose.animation.core.Animatable(0f) }
    var shown by remember { mutableStateOf(false) }
    androidx.compose.runtime.LaunchedEffect(expanded) {
        if (expanded) {
            shown = true
            progress.animateTo(1f, androidx.compose.animation.core.tween(if (sheet) 260 else 200))
        } else if (shown) {
            progress.animateTo(0f, androidx.compose.animation.core.tween(160))
            shown = false
        }
    }
    if (!shown && !expanded) return

    androidx.compose.runtime.DisposableEffect(Unit) {
        MenuShade.open.intValue = MenuShade.open.intValue + 1
        onDispose {
            MenuShade.open.intValue = (MenuShade.open.intValue - 1).coerceAtLeast(0)
            // always (the style can change while this menu closes: picking "From below" in the settings)
            MenuShade.sheet.floatValue = 0f
        }
    }
    // the panel's height for the page's blur, read while drawing (so only this menu changes per frame)
    androidx.compose.runtime.LaunchedEffect(sheet) {
        androidx.compose.runtime.snapshotFlow { progress.value }.collect { MenuShade.sheet.floatValue = if (sheet) it else 0f }
    }

    androidx.compose.ui.window.Popup(
        popupPositionProvider = FullScreen,
        onDismissRequest = onDismiss,
        properties = androidx.compose.ui.window.PopupProperties(focusable = true, dismissOnBackPress = true, dismissOnClickOutside = false, clippingEnabled = false),
    ) {
        val none = remember { androidx.compose.foundation.interaction.MutableInteractionSource() }
        Box(
            Modifier
                .fillMaxSize()
                .clickable(interactionSource = none, indication = null, onClick = onDismiss),
        ) {
            val v = progress.value
            if (sheet) {
                val height = MenuShade.SheetHeight
                Column(
                    Modifier
                        .align(Alignment.BottomCenter)
                        .fillMaxWidth()
                        .height(height)
                        .graphicsLayer {
                            translationY = (1f - v) * height.toPx()
                            alpha = (v * 1.6f).coerceAtMost(1f)
                        }
                        .clickable(interactionSource = none, indication = null) {}
                        .verticalScroll(androidx.compose.foundation.rememberScrollState())
                        .padding(top = 18.dp, bottom = 28.dp, start = 18.dp, end = 18.dp),
                    content = content,
                )
            } else {
                Column(
                    Modifier
                        .align(Alignment.Center)
                        .widthIn(min = 240.dp, max = 320.dp)
                        .graphicsLayer {
                            alpha = v
                            val grow = 0.94f + 0.06f * v
                            scaleX = grow
                            scaleY = grow
                        }
                        .verticalScroll(androidx.compose.foundation.rememberScrollState())
                        .padding(vertical = 12.dp),
                    content = content,
                )
            }
        }
    }
}

/** An entry of such a menu: its icon in the accent, the text, a check for the chosen one. */
@Composable
fun RemoteMenuItem(label: String, icon: ImageVector? = null, checked: Boolean = false, onClick: () -> Unit) {
    val accent = LocalAccent.current
    Row(
        Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick)
            .padding(horizontal = 16.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (icon != null) {
            Icon(icon, null, tint = LocalDecor.current, modifier = Modifier.size(20.dp))
            Spacer(Modifier.width(14.dp))
        }
        Text(
            label,
            color = if (checked) accent else Pal.Text,
            fontSize = 15.sp,
            fontWeight = if (checked) FontWeight.SemiBold else FontWeight.Normal,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.weight(1f),
        )
        if (checked) {
            Spacer(Modifier.width(10.dp))
            Icon(Icons.Rounded.Check, null, tint = accent, modifier = Modifier.size(18.dp))
        }
    }
}

/** The page's bottom fades out (where its text is cut off above the phone's buttons). */
fun Modifier.fadeBottom(on: Boolean): Modifier = if (!on) this else this
    .graphicsLayer(compositingStrategy = androidx.compose.ui.graphics.CompositingStrategy.Offscreen)
    .drawWithContent {
        drawContent()
        val fade = 28.dp.toPx().coerceAtMost(size.height / 3)
        drawRect(
            androidx.compose.ui.graphics.Brush.verticalGradient(
                0f to Color.Black,
                1f to Color.Transparent,
                startY = size.height - fade,
                endY = size.height,
            ),
            topLeft = androidx.compose.ui.geometry.Offset(0f, size.height - fade),
            size = androidx.compose.ui.geometry.Size(size.width, fade),
            blendMode = androidx.compose.ui.graphics.BlendMode.DstIn,
        )
    }

// ================================================================ the marks' motion (as the TV mode's selection motion)

/** How the marks of what is chosen or playing move (Settings › Look): off, pulse, wave, sweep. */
val LocalMotion = androidx.compose.runtime.compositionLocalOf { "off" }

/**
 * A mark's color (the bar beside the song playing, the tabs' underline), moving: pulse (it breathes), wave (its parts
 * brighten one after another), sweep (a bright part runs along it). vertical: along its height (a bar), else its width.
 */
@Composable
fun markBrush(accent: Color, vertical: Boolean = true): Brush {
    val motion = LocalMotion.current
    if (motion !in setOf("pulse", "wave", "sweep")) return SolidColor(accent)
    val t = rememberInfiniteTransition(label = "mark")
    val dim = { a: Float -> accent.copy(alpha = accent.alpha * a) }
    return when (motion) {
        "pulse" -> {
            val a by t.animateFloat(1f, 0.4f, infiniteRepeatable(tween(1100, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "pulse")
            SolidColor(dim(a))
        }
        "wave" -> {
            val phase by t.animateFloat(0f, 1f, infiniteRepeatable(tween(1800, easing = LinearEasing)), label = "wave")
            val parts = (0 until 3).map { i ->
                val c = kotlin.math.cos(2 * Math.PI * (phase - i / 3.0)).toFloat()
                dim(0.25f + 0.75f * (0.5f + 0.5f * c))
            }
            if (vertical) Brush.verticalGradient(parts) else Brush.horizontalGradient(parts)
        }
        else -> {
            val at by t.animateFloat(0f, 1f, infiniteRepeatable(tween(1300, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "sweep")
            val stops = arrayOf(0f to dim(0.3f), at.coerceIn(0.01f, 0.99f) to accent, 1f to dim(0.3f))
            if (vertical) Brush.verticalGradient(*stops) else Brush.horizontalGradient(*stops)
        }
    }
}

/** A mark's fill, breathing with the motion (1: as drawn; less: softer). */
@Composable
fun markFill(): Float {
    val motion = LocalMotion.current
    if (motion !in setOf("pulse", "wave", "sweep")) return 1f
    val t = rememberInfiniteTransition(label = "fill")
    val a by t.animateFloat(
        1f, if (motion == "pulse") 0.55f else 0.75f,
        infiniteRepeatable(tween(if (motion == "pulse") 1100 else 1600, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "fill",
    )
    return a
}

/**
 * A row of a list: a picture, two lines, and a ⋮ for its actions (also a long press). The chosen one (the song playing)
 * has the selection mark: the accent's bar at the left and a light fill.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
fun ListRow(
    title: String,
    subtitle: String,
    modifier: Modifier = Modifier,
    picture: (@Composable () -> Unit)? = null,
    leading: String? = null,
    trailing: String? = null,
    marked: Boolean = false,
    titleColor: Color = Pal.Text,
    actions: List<MenuAction> = emptyList(),
    handle: (@Composable () -> Unit)? = null,
    loved: Boolean = false,
    /** After the title, smaller and fainter: its romanization (a name in another script). */
    titleExtra: String = "",
    onClick: () -> Unit,
) {
    var open by remember { mutableStateOf(false) }
    val accent = LocalAccent.current
    Row(
        modifier
            .fillMaxWidth()
            .then(if (marked) Modifier.background(accent.copy(alpha = 0.12f * markFill())) else Modifier)
            .combinedClickable(onClick = onClick, onLongClick = { if (actions.isNotEmpty()) open = true })
            .height(LocalRowLook.current.height),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(
            Modifier
                .width(3.dp)
                .fillMaxHeight()
                .then(if (marked) Modifier.background(markBrush(accent)) else Modifier)
        )
        Spacer(Modifier.width(9.dp))
        if (leading != null) {
            // "12 ⋅ title": the number kept off the screen's edge, a dot between it and the title
            Text(
                leading,
                color = if (marked) accent else Pal.Dim,
                fontSize = 14.sp,
                textAlign = androidx.compose.ui.text.style.TextAlign.End,
                modifier = Modifier.padding(start = 8.dp).width(26.dp),
                maxLines = 1,
            )
            Text("⋅", color = if (marked) accent else Pal.Dim, fontSize = 16.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(horizontal = 8.dp))
        }
        if (picture != null) {
            Box(Modifier.size(LocalRowLook.current.picture)) { picture() }
            Spacer(Modifier.width(12.dp))
        }
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.Center) {
            val baseColor = if (marked) accent else titleColor
            Text(
                if (titleExtra.isBlank()) androidx.compose.ui.text.AnnotatedString(title) else androidx.compose.ui.text.buildAnnotatedString {
                    append(title)
                    pushStyle(androidx.compose.ui.text.SpanStyle(fontSize = 12.sp, color = baseColor.copy(alpha = 0.5f), fontWeight = FontWeight.Normal))
                    append("   ")
                    append(titleExtra)
                    pop()
                },
                color = baseColor,
                fontSize = 16.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                fontWeight = if (marked) FontWeight.SemiBold else FontWeight.Normal,
            )
            if (subtitle.isNotEmpty()) {
                Text(subtitle, color = Pal.Dim, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
        // at the right edge: the heart when loved, then the length, small
        if (loved) {
            Icon(Icons.Rounded.Favorite, null, tint = accent, modifier = Modifier.padding(start = 8.dp).size(13.dp))
        }
        if (trailing != null) {
            Text(trailing, color = Pal.Dim, fontSize = 12.sp, modifier = Modifier.padding(start = if (loved) 14.dp else 8.dp))
        }
        if (handle != null) handle()
        if (actions.isNotEmpty()) {
            Box {
                IconButton(onClick = { open = true }) {
                    Icon(Icons.Rounded.MoreVert, stringResource(R.string.more), tint = Pal.Dim)
                }
                ActionsMenu(open, { open = false }, actions)
            }
        } else {
            Spacer(Modifier.width(12.dp))
        }
    }
}

@Composable
fun SectionTitle(text: String) {
    Text(
        text.uppercase(),
        color = LocalDecor.current,
        fontSize = 12.sp,
        fontWeight = FontWeight.SemiBold,
        letterSpacing = 1.2.sp,
        modifier = Modifier.padding(start = 18.dp, end = 18.dp, top = 22.dp, bottom = 6.dp),
    )
}

/** A setting that is on or off, with what it does under it. */
@Composable
fun SettingSwitch(title: String, help: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(
        Modifier
            .fillMaxWidth()
            .clickable { onChange(!checked) }
            .padding(horizontal = 18.dp, vertical = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            Text(title, color = Pal.Text, fontSize = 16.sp)
            if (help.isNotEmpty()) Text(help, color = Pal.Dim, fontSize = 13.sp, modifier = Modifier.padding(top = 2.dp))
        }
        Spacer(Modifier.width(12.dp))
        Switch(
            checked = checked,
            onCheckedChange = onChange,
            colors = SwitchDefaults.colors(checkedTrackColor = LocalAccent.current, checkedThumbColor = Color.White),
        )
    }
}

/** A setting that opens something (a choice, a folder picker…), with its value and what it does. */
@Composable
fun SettingItem(title: String, help: String, value: String = "", danger: Boolean = false, onClick: () -> Unit) {
    Column(
        Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick)
            .padding(horizontal = 18.dp, vertical = 12.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(title, color = if (danger) Pal.Danger else Pal.Text, fontSize = 16.sp, modifier = Modifier.weight(1f))
            if (value.isNotEmpty()) {
                Text(value, color = LocalDecor.current, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(start = 12.dp))
            }
        }
        if (help.isNotEmpty()) Text(help, color = Pal.Dim, fontSize = 13.sp, modifier = Modifier.padding(top = 2.dp))
    }
}

@Composable
fun LineDivider() = HorizontalDivider(color = Pal.Line, thickness = 1.dp)

/** A message in the middle of an empty page. */
@Composable
fun EmptyNote(text: String, modifier: Modifier = Modifier) {
    Box(modifier.fillMaxSize().padding(32.dp), contentAlignment = Alignment.Center) {
        Text(text, color = Pal.Dim, fontSize = 15.sp, textAlign = androidx.compose.ui.text.style.TextAlign.Center)
    }
}

/** 3:07, 1:02:45. */
fun formatTime(ms: Long): String {
    if (ms < 0) return "0:00"
    val s = ms / 1000
    val h = s / 3600
    val m = (s % 3600) / 60
    val sec = s % 60
    return if (h > 0) "%d:%02d:%02d".format(h, m, sec) else "%d:%02d".format(m, sec)
}

/** "4 MB", "1.2 GB". */
fun formatBytes(bytes: Long): String = when {
    bytes >= 1L shl 30 -> "%.1f GB".format(bytes / (1L shl 30).toDouble())
    bytes >= 1L shl 20 -> "%.0f MB".format(bytes / (1L shl 20).toDouble())
    bytes >= 1L shl 10 -> "%.0f KB".format(bytes / (1L shl 10).toDouble())
    else -> "$bytes B"
}

/**
 * The mini player's bar (progress, volume): a thin rounded line, filled in the accent, with a light dot. A tap or a drag
 * sets it (onDone with 0..1); while dragging, onChange follows the finger.
 */
@Composable
fun ThinBar(
    fraction: Float,
    color: Color,
    modifier: Modifier = Modifier,
    height: Dp = 6.dp,
    dot: Boolean = true,
    onChange: ((Float) -> Unit)? = null,
    onDone: ((Float) -> Unit)? = null,
) {
    var dragging by remember { mutableStateOf<Float?>(null) }
    val done by androidx.compose.runtime.rememberUpdatedState(onDone)
    val change by androidx.compose.runtime.rememberUpdatedState(onChange)
    val shown = (dragging ?: fraction).coerceIn(0f, 1f)
    val shape = RoundedCornerShape(height / 2)
    androidx.compose.foundation.layout.BoxWithConstraints(
        modifier
            .height(26.dp)
            .pointerInput(Unit) {
                detectTapGestures { o ->
                    val f = (o.x / size.width).coerceIn(0f, 1f)
                    done?.invoke(f)
                }
            }
            .pointerInput(Unit) {
                detectHorizontalDragGestures(
                    onDragStart = { o -> dragging = (o.x / size.width).coerceIn(0f, 1f) },
                    onDragEnd = {
                        dragging?.let { done?.invoke(it) }
                        dragging = null
                    },
                    onDragCancel = { dragging = null },
                ) { c, _ ->
                    val f = (c.position.x / size.width).coerceIn(0f, 1f)
                    dragging = f
                    change?.invoke(f)
                }
            },
        contentAlignment = Alignment.CenterStart,
    ) {
        Box(Modifier.fillMaxWidth().height(height).background(Color.White.copy(alpha = 0.16f), shape))
        Box(Modifier.fillMaxWidth(shown).height(height).background(color, shape))
        if (dot) {
            val d = if (dragging != null) 17.dp else 13.dp
            Box(
                Modifier
                    .offset(x = maxWidth * shown - d / 2)
                    .size(d)
                    .background(Pal.Text, androidx.compose.foundation.shape.CircleShape)
            )
        }
    }
}


/** A song's cover in a list, or none (Settings › Library › Covers in the lists). */
@Composable
fun songPicture(vm: RemoteViewModel, coverTrack: String): (@Composable () -> Unit)? =
    coverPicture(vm, coverTrack, LocalRowLook.current.covers)

/** A cover for a list's row, or none. */
fun coverPicture(vm: RemoteViewModel, coverTrack: String, show: Boolean): (@Composable () -> Unit)? {
    if (!show) return null
    val picture: @Composable () -> Unit = { Cover(vm.artUrl(coverTrack), Modifier.fillMaxSize()) }
    return picture
}

/** A scrolling list's top fades in (its rows pass under the search line and the tabs softly). */
fun Modifier.fadeTop(strength: () -> Float = { 1f }): Modifier = this
    .graphicsLayer(compositingStrategy = androidx.compose.ui.graphics.CompositingStrategy.Offscreen)
    .drawWithContent {
        drawContent()
        // (strength 0: no fade, as on an album's page before it is scrolled; read while drawing)
        val fade = 20.dp.toPx().coerceAtMost(size.height / 3) * strength().coerceIn(0f, 1f)
        if (fade < 0.5f) return@drawWithContent
        drawRect(
            androidx.compose.ui.graphics.Brush.verticalGradient(0f to Color.Transparent, 1f to Color.Black, startY = 0f, endY = fade),
            size = androidx.compose.ui.geometry.Size(size.width, fade),
            blendMode = androidx.compose.ui.graphics.BlendMode.DstIn,
        )
    }

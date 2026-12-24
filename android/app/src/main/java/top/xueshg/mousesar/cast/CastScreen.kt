package top.xueshg.mousesar.cast

import android.os.Build
import android.os.SystemClock
import android.view.Display
import android.view.SurfaceHolder
import android.view.SurfaceView
import androidx.activity.compose.BackHandler
import androidx.activity.compose.LocalActivity
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.SizeTransform
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.ripple
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameMillis
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.layout.layout
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.IntRect
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.roundToIntRect
import androidx.compose.ui.viewinterop.AndroidView
import java.util.Locale
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.roundToInt
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.launch
import top.xueshg.mousesar.TouchpadArea
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.connection.LowLatencyWifi
import top.xueshg.mousesar.connection.PcConnection
import top.xueshg.mousesar.core.cast.MoveLog
import top.xueshg.mousesar.core.cast.PictureTransform
import top.xueshg.mousesar.core.protocol.CastStarted
import top.xueshg.mousesar.core.protocol.CastStopped
import top.xueshg.mousesar.core.protocol.CursorPosition
import top.xueshg.mousesar.core.protocol.DisplayInfo
import top.xueshg.mousesar.core.protocol.DisplayList
import top.xueshg.mousesar.core.protocol.DrawOwnCursor
import top.xueshg.mousesar.core.protocol.DrawSystemCursor
import top.xueshg.mousesar.core.protocol.FollowCursor
import top.xueshg.mousesar.core.protocol.OwnCursor
import top.xueshg.mousesar.core.protocol.RequestDisplays
import top.xueshg.mousesar.core.protocol.RequestWindows
import top.xueshg.mousesar.core.protocol.SetWindowInFront
import top.xueshg.mousesar.core.protocol.StartCast
import top.xueshg.mousesar.core.protocol.StartWindowCast
import top.xueshg.mousesar.core.protocol.StopCast
import top.xueshg.mousesar.core.protocol.SystemCursorAt
import top.xueshg.mousesar.core.protocol.SystemCursorShape
import top.xueshg.mousesar.core.protocol.WindowCastStarted
import top.xueshg.mousesar.core.protocol.WindowCondition
import top.xueshg.mousesar.core.protocol.WindowInfo
import top.xueshg.mousesar.core.protocol.WindowList
import top.xueshg.mousesar.core.protocol.WindowState
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.settings.CAST_BITRATES
import top.xueshg.mousesar.settings.CAST_HEIGHTS
import top.xueshg.mousesar.settings.CAST_RATES
import top.xueshg.mousesar.settings.CAST_RATES_HINT
import top.xueshg.mousesar.settings.CAST_READOUT_HINT
import top.xueshg.mousesar.ui.ChoiceButtons
import top.xueshg.mousesar.ui.EmphasizedDecelerate
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.buzz
import top.xueshg.mousesar.ui.pressedShape

/** 输入方式 in 投屏模式: what a finger on the picture does. 键盘输入 is a panel that opens beside either. */
enum class CastInput(val label: String, val icon: ImageVector) {
    Touchpad("触控板", MouseSarIcons.Touchpad),
    Touchscreen("触屏", MouseSarIcons.Touch),
}

private val ToolSize = 52.dp

/** How long the picture stays put after a finger lifted in 触屏输入, before it follows the cursor again. */
private const val SETTLE_MILLIS = 400L

/** Time constant of the picture's glide towards the cursor. */
private const val GLIDE_MILLIS = 110f

/**
 * 投屏模式: a 电脑端 display, live, or one window that is then controlled on its own (单独控制窗口). The toolbar chooses
 * what fingers on the picture do (触控板 or 触屏), opens the keyboard panel below the picture, chooses display or window,
 * zooms, hides everything else ([full]) and leads to 画面设置 (resolution, bitrate).
 *
 * The keyboard leaves less height, so the picture then fills what is left and keeps this phone's cursor (the 独立光标,
 * or the system's) in the middle; with the 触控板 it does the same when zoomed in. [sideways] puts the toolbar at the
 * right edge, so it costs no height.
 */
@Composable
fun CastScreen(contentPadding: PaddingValues, sideways: Boolean, full: Boolean, onFull: (Boolean) -> Unit) {
    val context = LocalContext.current
    val settings = AppSettings.get(context)
    val scope = rememberCoroutineScope()
    val connected = ConnectionManager.state.collectAsState().value as? ConnectionManager.State.Connected
    var displays by remember { mutableStateOf<List<DisplayInfo>>(emptyList()) }
    var windows by remember { mutableStateOf<List<WindowInfo>?>(null) }
    /** The window to control on its own; null for the whole display. */
    var window by remember { mutableStateOf<WindowInfo?>(null) }
    var windowCondition by remember { mutableStateOf(WindowCondition.Normal) }
    var windowInFront by remember { mutableStateOf(false) }
    /** The 电脑端 confirmed the cast: of this display, or of the window (0). */
    var started by remember { mutableStateOf<Int?>(null) }
    /** Why there is no cast, as the 电脑端 or this page sees it; the player's own state is separate. */
    var refused by remember { mutableStateOf<String?>(null) }
    val input = CastInput.entries.firstOrNull { it.name == settings.castInput } ?: CastInput.Touchpad
    var keyboard by rememberSaveable { mutableStateOf(false) }
    var zoomMode by remember { mutableStateOf(false) }
    /** What the user zoomed to, or the picture has glided to; what shows is [shown]. */
    var chosen by remember { mutableStateOf(PictureTransform()) }
    var cursor by remember { mutableStateOf<CursorPosition?>(null) }
    /** The 独立光标, which this phone draws over the picture itself; the 电脑端 leaves it out there. */
    val ownCursor = remember(connected?.connection) { CastCursor(connected?.connection?.moves ?: MoveLog()) }
    /** The system's in 接管光标, likewise. */
    val systemCursor = remember(connected?.connection) { CastSystemCursor(connected?.connection?.moves ?: MoveLog()) }
    var touching by remember { mutableStateOf(false) }
    var showSettings by remember { mutableStateOf(false) }
    var showTargets by remember { mutableStateOf(false) }
    val player = remember { CastPlayer(scope) }
    val videoSize = player.videoSize

    fun startCast(list: List<DisplayInfo> = displays) {
        player.compatible = settings.castCompatible
        player.fps = settings.castFps
        window?.let {
            refused = null
            ConnectionManager.send(listOf(DrawSystemCursor(true), StartWindowCast(it.id, settings.castMaxHeight, settings.castBitrateKbps, settings.castFps)))
            return
        }
        val display = list.firstOrNull { it.id == settings.castDisplayId } ?: list.firstOrNull { it.primary } ?: list.firstOrNull()
        refused = if (display == null) "电脑端没有可投屏的显示器" else null
        if (display == null) return
        ConnectionManager.send(listOf(DrawSystemCursor(true), StartCast(display.id, settings.castMaxHeight, settings.castBitrateKbps, settings.castFps)))
    }

    /** Another display or window. The picture's place and size are for the old one. */
    fun show(target: WindowInfo?) {
        window = target
        windowCondition = WindowCondition.Normal
        windowInFront = false
        chosen = PictureTransform()
        cursor = null
        showTargets = false
        startCast()
    }

    // (Re)start whenever the control connection is (re)established.
    LaunchedEffect(connected?.connection) {
        val connection = connected ?: return@LaunchedEffect
        player.target = Triple(connection.pc.host, connection.pc.port, connection.pc.fingerprint)
        started = null
        windowInFront = false
        // Subscribe before asking, so the answer cannot slip past.
        launch(start = CoroutineStart.UNDISPATCHED) {
            ConnectionManager.incoming.collect { message ->
                when (message) {
                    is DisplayList -> {
                        displays = message.displays
                        if (started == null) startCast(message.displays)
                    }
                    is CastStarted -> {
                        started = message.displayId
                        ConnectionManager.send(listOf(DrawOwnCursor(true)))
                        player.want()
                    }
                    is WindowList -> windows = message.windows
                    is WindowCastStarted -> {
                        started = 0
                        windowCondition = WindowCondition.Normal
                        ConnectionManager.send(listOf(DrawOwnCursor(true)))
                        player.want()
                    }
                    is WindowState -> windowCondition = message.state
                    is CastStopped -> {
                        refused = message.reason
                        window = null // closed, or ended at the PC: trying again shows the whole display
                    }
                    is CursorPosition -> cursor = message
                    is OwnCursor -> ownCursor.report(message)
                    is SystemCursorShape -> systemCursor.learn(message)
                    is SystemCursorAt -> systemCursor.report(message)
                    else -> Unit
                }
            }
        }
        ConnectionManager.send(listOf(RequestDisplays))
    }
    DisposableEffect(Unit) {
        onDispose {
            ConnectionManager.send(listOf(StopCast))
            player.stop()
        }
    }

    val following = !zoomMode && (keyboard || (input == CastInput.Touchpad && chosen.scale > 1f))
    LaunchedEffect(following, connected?.connection) { if (following) ConnectionManager.send(listOf(FollowCursor(true))) }
    LaunchedEffect(following, keyboard) {
        if (!following) return@LaunchedEffect
        var liftedAt = 0L
        var lastFrame = 0L
        snapshotFlow { cursor to touching }.drop(if (keyboard) 0 else 1).collectLatest { (to, held) ->
            if (held) {
                // The picture must not slide away from under the fingers.
                liftedAt = Long.MAX_VALUE
                return@collectLatest
            }
            if (liftedAt == Long.MAX_VALUE) liftedAt = SystemClock.uptimeMillis()
            delay(liftedAt + SETTLE_MILLIS - SystemClock.uptimeMillis())
            val x = (to ?: return@collectLatest).x / 65535f
            val y = to.y / 65535f
            while (abs(chosen.focusX - x) + abs(chosen.focusY - y) > 0.0003f) {
                withFrameMillis { now ->
                    val step = 1 - exp(-(now - lastFrame).coerceIn(1, 34) / GLIDE_MILLIS)
                    lastFrame = now
                    chosen = chosen.copy(focusX = chosen.focusX + (x - chosen.focusX) * step, focusY = chosen.focusY + (y - chosen.focusY) * step)
                }
            }
        }
    }
    LowLatencyWifi()
    FastestRefresh()
    BackHandler(full) { onFull(false) }
    BackHandler(keyboard) { keyboard = false }

    // Where the picture may be: what the toolbar and the keyboard panel leave.
    var page by remember { mutableStateOf<LayoutCoordinates?>(null) }
    var room by remember { mutableStateOf(Rect.Zero) }
    val filled by animateFloatAsState(if (keyboard) 1f else 0f, tween(300, easing = EmphasizedDecelerate), label = "fill")
    val shown: () -> PictureTransform = {
        val video = player.videoSize
        if (video == null || room.isEmpty || filled == 0f) chosen
        else {
            val cover = PictureTransform.coverScale(room.width, room.height, video.width.toFloat(), video.height.toFloat())
            chosen.copy(scale = max(chosen.scale, 1 + (cover - 1) * filled))
        }
    }

    val tools: @Composable (Modifier) -> Unit = { modifier ->
        CastInput.entries.forEach { method ->
            Tool(method.icon, method.label, selected = input == method && !zoomMode, modifier) { settings.castInput = method.name; zoomMode = false }
        }
        Tool(MouseSarIcons.Keyboard, "键盘", selected = keyboard, modifier) { keyboard = !keyboard }
        Tool(MouseSarIcons.Window, "窗口", selected = window != null, modifier) {
            windows = null
            ConnectionManager.send(listOf(RequestDisplays, RequestWindows))
            showTargets = true
        }
        Tool(MouseSarIcons.Zoom, "缩放", selected = zoomMode, modifier) { zoomMode = !zoomMode }
        Tool(MouseSarIcons.Fullscreen, "全屏", selected = false, modifier) { onFull(true) }
        Tool(MouseSarIcons.Settings, "画面", selected = false, modifier) { showSettings = true }
    }
    // A minimized window has no picture to be in the way of, and only the bar can bring it back.
    val windowBarOpen = settings.castWindowBar || windowCondition == WindowCondition.Minimized
    // In full screen only when there is something to do about the window.
    val windowBarShown = window != null && (!full || windowCondition != WindowCondition.Normal)
    val windowBar: @Composable (Modifier) -> Unit = { modifier ->
        window?.takeIf { started != null && refused == null }?.let { shown ->
            AnimatedContent(
                windowBarOpen, modifier,
                transitionSpec = { fadeIn(tween(200)) togetherWith fadeOut(tween(100)) using SizeTransform(clip = false) },
                contentAlignment = Alignment.TopCenter, label = "window bar",
            ) { open ->
                if (open) WindowBar(
                    shown.title, windowCondition, windowInFront,
                    onFront = { front ->
                        windowInFront = front
                        ConnectionManager.send(listOf(SetWindowInFront(front)))
                    },
                    onRestore = ::startCast,
                    onFold = { settings.castWindowBar = false },
                    onLeave = { show(null) },
                ) else FoldedWindowBar(windowCondition != WindowCondition.Normal) { settings.castWindowBar = true }
            }
        }
    }

    Box(Modifier.fillMaxSize().background(Color.Black).onGloballyPositioned { page = it }) {
        // A surface of its own, which the decoder's pictures go to the screen from directly. In a TextureView each would
        // first wait to be drawn with the rest of the page, one or two of the screen's pictures later.
        AndroidView(
            factory = { ctx -> SurfaceView(ctx).apply { holder.addCallback(player.surfaceListener(this)) } },
            update = { view -> videoSize?.let { view.holder.setFixedSize(it.width, it.height) } },
            modifier = Modifier.fillMaxSize().layout { view, page ->
                val place = pictureBounds(shown(), room, player.videoSize) ?: IntRect(0, 0, page.maxWidth, page.maxHeight)
                val placeable = view.measure(Constraints.fixed(place.width, place.height))
                layout(page.maxWidth, page.maxHeight) { placeable.place(place.topLeft) }
            },
        )

        // Where the picture is within the room there is for it.
        val pictureRect: () -> FloatArray? = {
            player.videoSize?.takeIf { !room.isEmpty }?.let { size ->
                shown().pictureRect(room.width, room.height, size.width.toFloat(), size.height.toFloat())
            }
        }
        val picture = @Composable { modifier: Modifier ->
            Box(modifier.onGloballyPositioned { here -> page?.takeIf { it.isAttached }?.let { room = it.localBoundingBoxOf(here, clipBounds = false) } }) {
                val video = videoSize
                when {
                    zoomMode && video != null -> Box(
                        Modifier.fillMaxSize().pointerInput(video) {
                            detectTransformGestures { centroid, pan, zoom, _ ->
                                chosen = shown().gesture(
                                    centroid.x, centroid.y, zoom, pan.x, pan.y, room.width, room.height, video.width.toFloat(), video.height.toFloat(),
                                )
                            }
                        },
                    )
                    input == CastInput.Touchpad -> TouchpadArea({ ConnectionManager.send(it); ownCursor.sent(it); systemCursor.sent(it) }, Modifier.fillMaxSize())
                    else -> started?.let {
                        TouchscreenInput(
                            it,
                            pictureRect,
                            onTouching = { down -> touching = down },
                            onFinger = ownCursor::touch,
                            Modifier.fillMaxSize(),
                        )
                    }
                }
                if (refused == null && player.state == VideoState.Playing) {
                    val label = if (settings.cursorShowLabel) ConnectionManager.deviceName(context) else null
                    CastCursorLayer(ownCursor, settings.cursorAppearance, label, settings.cursorLabel, pictureRect, Modifier.fillMaxSize())
                    CastSystemCursorLayer(systemCursor, pictureRect, Modifier.fillMaxSize())
                    if (settings.castReadout && connected != null) {
                        CastReadout(player, connected.connection, Modifier.align(Alignment.TopStart).padding(8.dp).padding(top = if (windowBarShown && windowBarOpen) 52.dp else 0.dp))
                    }
                }
                (refused ?: player.state.describe())?.let { text ->
                    CastMessage(text, over = refused != null || player.state is VideoState.Ended, Modifier.align(Alignment.Center)) {
                        ConnectionManager.send(listOf(RequestDisplays))
                        player.stop()
                        started = null
                    }
                }
                // Folded it is in the middle too: a window has nothing there but its title, in the corner its tabs or menu.
                if (windowBarShown) windowBar(Modifier.align(Alignment.TopCenter).padding(6.dp).widthIn(max = 460.dp))
                if (chosen.scale > 1f) {
                    PictureButton(Modifier.align(Alignment.BottomCenter).padding(8.dp), "还原画面大小", { chosen = PictureTransform() }) {
                        Text("%.1f 倍 · 还原".format(chosen.scale), Modifier.padding(horizontal = 14.dp), color = Color.White, style = MaterialTheme.typography.labelLarge)
                    }
                }
                if (full) {
                    Column(Modifier.align(Alignment.TopEnd).padding(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        PictureButton(Modifier, "退出全屏", { onFull(false) }) { Icon(MouseSarIcons.ExitFullscreen, null, tint = Color.White) }
                        PictureButton(Modifier, if (keyboard) "收起键盘" else "键盘", { keyboard = !keyboard }) { Icon(MouseSarIcons.Keyboard, null, tint = Color.White) }
                    }
                }
            }
        }
        val panel = @Composable { modifier: Modifier ->
            AnimatedVisibility(
                keyboard,
                enter = expandVertically(tween(300, easing = EmphasizedDecelerate), Alignment.Top) + fadeIn(),
                exit = shrinkVertically(tween(200), Alignment.Top) + fadeOut(),
            ) { KeyboardPanel(sideways, onClose = { keyboard = false }, modifier) }
        }

        if (sideways) {
            Row(Modifier.fillMaxSize().padding(contentPadding)) {
                Column(Modifier.weight(1f)) {
                    picture(Modifier.weight(1f).fillMaxWidth())
                    panel(Modifier.fillMaxHeight(0.62f))
                }
                if (!full) Column(Modifier.width(ToolSize + 8.dp).fillMaxHeight().verticalScroll(rememberScrollState()), Arrangement.Center, Alignment.CenterHorizontally) { tools(Modifier.width(ToolSize)) }
            }
        } else {
            Column(Modifier.fillMaxSize().padding(contentPadding)) {
                if (!full) Row(Modifier.fillMaxWidth().padding(horizontal = 6.dp, vertical = 4.dp), Arrangement.SpaceEvenly) { tools(Modifier.weight(1f)) }
                picture(Modifier.weight(1f).fillMaxWidth())
                panel(Modifier.height(300.dp))
            }
        }
    }

    if (showTargets) {
        val display = displays.firstOrNull { it.id == settings.castDisplayId } ?: displays.firstOrNull { it.primary }
        CastTargetSheet(
            displays, windows, display?.id, window?.id,
            onDisplay = { settings.castDisplayId = it.id; show(null) },
            onWindow = ::show,
            onDismiss = { showTargets = false },
        )
    }
    if (showSettings) {
        CastSettingsDialog(settings, onDismiss = { showSettings = false }) {
            showSettings = false
            // Another way of making the picture needs a new connection; anything else changes on this one.
            if (player.compatible != settings.castCompatible) player.stop()
            startCast()
        }
    }
}

/** A toolbar button: an icon with its name below, so nobody has to guess. */
@Composable
private fun Tool(icon: ImageVector, label: String, selected: Boolean, modifier: Modifier, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    val view = LocalView.current
    val color = if (selected) colors.onPrimaryContainer else colors.onSurface
    val touches = remember { MutableInteractionSource() }
    Column(
        modifier
            .height(ToolSize)
            .clip(pressedShape(touches, resting = 16.dp, pressed = 26.dp))
            .background(if (selected) colors.primaryContainer else Color.Transparent)
            .clickable(touches, ripple(), role = Role.Button) { view.buzz(); onClick() }
            .semantics { this.selected = selected },
        Arrangement.Center, Alignment.CenterHorizontally,
    ) {
        Icon(icon, null, Modifier.size(22.dp), tint = color)
        Text(label, color = color, style = MaterialTheme.typography.labelSmall, maxLines = 1)
    }
}

/** A small see-through button on the picture itself. */
@Composable
private fun PictureButton(modifier: Modifier, description: String, onClick: () -> Unit, content: @Composable () -> Unit) {
    val touches = remember { MutableInteractionSource() }
    Box(
        modifier.heightIn(min = 40.dp).widthIn(min = 40.dp).clip(pressedShape(touches, resting = 20.dp, pressed = 12.dp)).background(Color.Black.copy(alpha = 0.55f))
            .clickable(touches, ripple(), role = Role.Button, onClickLabel = description, onClick = onClick).semantics { contentDescription = description },
        contentAlignment = Alignment.Center,
    ) { content() }
}

/** What is left of the [WindowBar] when it is folded away. [trouble]: it has something to say. */
@Composable
internal fun FoldedWindowBar(trouble: Boolean, onOpen: () -> Unit) = PictureButton(Modifier, "展开窗口操作", onOpen) {
    val color = if (trouble) MaterialTheme.colorScheme.error else Color.White
    Row(Modifier.padding(horizontal = 12.dp), Arrangement.spacedBy(4.dp), Alignment.CenterVertically) {
        Icon(MouseSarIcons.Window, null, Modifier.size(18.dp), tint = color)
        Icon(MouseSarIcons.Down, null, Modifier.size(14.dp), tint = color)
    }
}

/** How fast the cast is, once a second. */
@Composable
private fun CastReadout(player: CastPlayer, connection: PcConnection, modifier: Modifier) {
    var text by remember { mutableStateOf<String?>(null) }
    LaunchedEffect(player, connection) {
        player.reading() // what came before does not count
        while (true) {
            connection.ping()
            delay(1_000)
            text = player.reading()?.let { castReadout(it, connection.roundTripMillis.value) }
        }
    }
    text?.let {
        Text(
            it, modifier.clip(RoundedCornerShape(12.dp)).background(Color.Black.copy(alpha = 0.55f)).padding(horizontal = 10.dp, vertical = 5.dp),
            color = Color.White, style = MaterialTheme.typography.labelMedium,
        )
    }
}

internal fun castReadout(reading: CastMeter.Reading, roundTripMillis: Float?): String = listOfNotNull(
    "每秒 ${reading.picturesPerSecond} 张",
    String.format(Locale.ROOT, "%.1f Mbps", reading.megabitsPerSecond),
    reading.decodeMillis?.let { "解码 ${it.roundToInt()} ms" },
    roundTripMillis?.let { "往返 ${it.roundToInt()} ms" },
).joinToString(" · ")

/** In place of the picture: what it is waiting for, or why there is none and a way to try again. */
@Composable
private fun CastMessage(text: String, over: Boolean, modifier: Modifier, onRetry: () -> Unit) {
    Column(modifier.padding(24.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(14.dp)) {
        if (!over) CircularProgressIndicator(color = Color.White, modifier = Modifier.size(28.dp), strokeWidth = 3.dp)
        Text(text, color = Color.White, textAlign = TextAlign.Center)
        if (over) Button(onClick = onRetry, shapes = ButtonDefaults.shapes()) { Text("重试") }
    }
}

/**
 * 键盘输入: the 键盘模式 input below the picture, with a button to close it. Upright it shows the text box and function
 * keys, [sideways] the full PC keyboard. With the phone's input method open only the text box is left, and the panel
 * shrinks to it ([modifier] sizes it otherwise).
 */
@Composable
private fun KeyboardPanel(sideways: Boolean, onClose: () -> Unit, modifier: Modifier) {
    val typing = WindowInsets.ime.getBottom(LocalDensity.current) > 0
    // A Surface keeps touches on the panel from reaching what is behind it.
    Surface(
        (if (typing) Modifier else modifier).fillMaxWidth().padding(horizontal = 6.dp, vertical = 4.dp),
        shape = RoundedCornerShape(22.dp),
        color = MaterialTheme.colorScheme.surfaceContainerLow,
    ) {
        KeyboardScreen(ConnectionManager::send, Modifier.padding(8.dp), fitHeight = true, fullKeyboard = sideways, onClose = onClose)
    }
}

/** Where on the page the picture is, in the [room] there is for it; null while that is not known. */
private fun pictureBounds(transform: PictureTransform, room: Rect, video: IntSize?): IntRect? {
    if (video == null || room.isEmpty) return null
    val (left, top, width, height) = transform.pictureRect(room.width, room.height, video.width.toFloat(), video.height.toFloat())
    return Rect(Offset(room.left + left, room.top + top), Size(width, height)).roundToIntRect()
}

/**
 * Owns the video connection: starts it once there is both a surface to draw on and a confirmed cast, and stops it
 * when either goes away. All of it on the main thread; [state] says how far it is.
 */
private class CastPlayer(private val scope: CoroutineScope) {
    var target: Triple<String, Int, String>? = null
    var compatible = false
    var fps = 60
    var videoSize by mutableStateOf<IntSize?>(null)
        private set
    var state by mutableStateOf<VideoState>(VideoState.Connecting)
        private set
    private var surface: android.view.Surface? = null
    private var stream: VideoStream? = null
    private var wanted = false

    /** What came since the last time this was asked; null without a picture. */
    fun reading(): CastMeter.Reading? = stream?.meter?.read()

    fun surfaceListener(view: SurfaceView) = object : SurfaceHolder.Callback {
        override fun surfaceCreated(holder: SurfaceHolder) {
            surface = holder.surface
            // Or the screen may slow down to as many pictures as there are of the video, and each waits longer for its turn.
            if (Build.VERSION.SDK_INT >= 30) view.display?.let {
                holder.surface.setFrameRate(it.fastestRefresh(), android.view.Surface.FRAME_RATE_COMPATIBILITY_DEFAULT)
            }
            update()
        }

        /** Also when the app is left: coming back starts the video anew. */
        override fun surfaceDestroyed(holder: SurfaceHolder) {
            stream?.closeNow()
            stream = null
            surface = null
        }

        override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) = Unit
    }

    /** The 电脑端 confirmed the cast: connect, unless a connection is already showing it. */
    fun want() {
        wanted = true
        update()
    }

    fun stop() {
        wanted = false
        stopStream()
    }

    private fun update() {
        val (host, port, fingerprint) = target ?: return
        val surface = surface ?: return
        if (!wanted || stream != null) return
        lateinit var mine: VideoStream
        mine = VideoStream(
            surface,
            fps,
            compatible,
            onFormat = { w, h -> onMain(mine) { videoSize = IntSize(w, h) } },
            onState = { new ->
                onMain(mine) {
                    // A late "still waiting" must not cover up the picture.
                    if (!(new is VideoState.Waiting && state == VideoState.Playing)) state = new
                    if (new is VideoState.Ended) stream = null
                }
            },
        )
        stream = mine
        mine.start(scope, host, port, fingerprint)
    }

    /** Runs [action] on the main thread, if [from] is still the current connection by then. */
    private fun onMain(from: VideoStream, action: () -> Unit) {
        scope.launch(Dispatchers.Main) { if (stream === from) action() }
    }

    private fun stopStream() {
        stream?.close()
        stream = null
    }
}

/**
 * While this is on screen, the screen refreshes as often as it can: phones slow down when nobody touches them, and each
 * picture then waits longer to be shown.
 */
@Composable
private fun FastestRefresh() {
    val window = LocalActivity.current?.window ?: return
    val view = LocalView.current
    DisposableEffect(window) {
        fun prefer(rate: Float) { window.attributes = window.attributes.apply { preferredRefreshRate = rate } }
        view.display?.let { prefer(it.fastestRefresh()) }
        onDispose { prefer(0f) }
    }
}

/** The most often this screen can refresh at the size it has now. */
private fun Display.fastestRefresh(): Float {
    val now = mode
    return supportedModes.filter { it.physicalWidth == now.physicalWidth && it.physicalHeight == now.physicalHeight }.maxOfOrNull { it.refreshRate } ?: 0f
}

/** What to say while there is no picture; null once there is one. */
private fun VideoState.describe(): String? = when (this) {
    VideoState.Connecting -> "正在连接画面…"
    is VideoState.Waiting -> if (frames == 0) "已连接，等待电脑端送来画面…" else "收到画面，正在解码…"
    VideoState.Playing -> null
    is VideoState.Ended -> reason ?: "电脑端关闭了画面连接"
}

@Composable
private fun CastSettingsDialog(settings: AppSettings, onDismiss: () -> Unit, onApply: () -> Unit) {
    var height by remember { mutableStateOf(settings.castMaxHeight) }
    var bitrate by remember { mutableStateOf(settings.castBitrateKbps) }
    var fps by remember { mutableStateOf(settings.castFps) }
    var compatible by remember { mutableStateOf(settings.castCompatible) }
    var readout by remember { mutableStateOf(settings.castReadout) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("画面设置") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("分辨率", style = MaterialTheme.typography.titleSmall)
                ChoiceButtons(CAST_HEIGHTS, height) { height = it }
                Text("帧率", style = MaterialTheme.typography.titleSmall)
                ChoiceButtons(CAST_RATES, fps) { fps = it }
                Text("$CAST_RATES_HINT。", style = MaterialTheme.typography.bodySmall)
                Text("码率", style = MaterialTheme.typography.titleSmall)
                ChoiceButtons(CAST_BITRATES, bitrate) { bitrate = it }
                Text("自动：网络变差时降低码率和分辨率，画面不断流。", style = MaterialTheme.typography.bodySmall)
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text("兼容方式", style = MaterialTheme.typography.titleSmall)
                        Text("电脑端不用显卡编码，最高 1080p 30 帧。画面不正常时打开。", style = MaterialTheme.typography.bodySmall)
                    }
                    Switch(compatible, onCheckedChange = { compatible = it })
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text("显示帧率和延迟", style = MaterialTheme.typography.titleSmall)
                        Text("$CAST_READOUT_HINT。", style = MaterialTheme.typography.bodySmall)
                    }
                    Switch(readout, onCheckedChange = { readout = it })
                }
            }
        },
        confirmButton = {
            TextButton(onClick = {
                settings.castMaxHeight = height
                settings.castBitrateKbps = bitrate
                settings.castFps = fps
                settings.castCompatible = compatible
                settings.castReadout = readout
                onApply()
            }, shapes = ButtonDefaults.shapes()) { Text("应用") }
        },
        dismissButton = { TextButton(onClick = onDismiss, shapes = ButtonDefaults.shapes()) { Text("取消") } },
    )
}

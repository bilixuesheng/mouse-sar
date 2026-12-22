package top.xueshg.mousesar.overlay

import android.view.MotionEvent
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.LocalMinimumInteractiveComponentSize
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInteropFilter
import androidx.compose.ui.layout.layout
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.TouchpadScreen
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.ui.CursorShape
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.drawCursorArrow
import top.xueshg.mousesar.ui.drawCursorGlow
import kotlin.math.abs
import kotlin.math.roundToInt

private val TitleBarHeight = 40.dp
/** Room for the title bar's buttons. */
private val MinWidth = 240.dp
private val MinHeight = 200.dp
private val EdgeGrip = 14.dp
private val CornerGrip = 28.dp

/**
 * 悬浮窗 content. Expanded: a title bar (drag to move; 触控板 / 键盘 tabs; 回到 App, 透明度, 收起, 关闭), the mode screen,
 * and grips on the left, right and bottom edges and corners to resize. Collapsed: a ball parked at a screen edge;
 * tap to expand, drag to move. Position, size, mode, opacity and collapsed state are remembered in [AppSettings].
 *
 * [rect] reads the window's current place (the service owns it); [onRect] moves or resizes the window.
 */
@Composable
fun FloatingWindow(
    rect: () -> WindowRect,
    screen: () -> Pair<Int, Int>,
    onRect: (WindowRect) -> Unit,
    onFocusable: (Boolean) -> Unit,
    onAlpha: (Float) -> Unit,
    onClose: () -> Unit,
    onBackToApp: () -> Unit,
) {
    val settings = AppSettings.get(LocalContext.current)
    val density = LocalDensity.current
    val configuration = LocalConfiguration.current
    val geometry = remember(configuration.screenWidthDp, configuration.screenHeightDp) {
        val (width, height) = screen()
        with(density) { FloatingGeometry(width, height, MinWidth.roundToPx(), MinHeight.roundToPx()) }
    }
    val ballPx = with(density) { settings.floatingBallSize.dp.roundToPx() }
    val collapsed = settings.floatingCollapsed
    val keyboard = settings.floatingKeyboard

    fun expandedRect(): WindowRect = if (settings.floatingWidth > 0) {
        geometry.restore(WindowRect(settings.floatingX, settings.floatingY, settings.floatingWidth, settings.floatingHeight))
    } else {
        geometry.initial()
    }

    fun saveExpanded(r: WindowRect) {
        settings.floatingX = r.x; settings.floatingY = r.y
        settings.floatingWidth = r.width; settings.floatingHeight = r.height
    }

    // Lay the window out whenever it collapses or expands, and when the screen rotates.
    LaunchedEffect(collapsed, geometry, ballPx, settings.floatingWidth < 0) {
        if (collapsed) {
            val start = expandedRect()
            val centerX = if (settings.floatingBallX >= 0) settings.floatingBallX + ballPx / 2 else start.x + start.width / 2
            val centerY = if (settings.floatingBallY >= 0) settings.floatingBallY + ballPx / 2 else start.y + start.height / 2
            val (x, y) = geometry.parkBall(centerX, centerY, ballPx)
            onRect(WindowRect(x, y, ballPx, ballPx))
        } else {
            onRect(expandedRect().also(::saveExpanded))
        }
    }
    LaunchedEffect(collapsed, keyboard) { onFocusable(keyboard && !collapsed) }
    LaunchedEffect(settings.floatingAlpha) { onAlpha(settings.floatingAlpha) }

    if (collapsed) {
        Ball(
            onDrag = { dx, dy -> rect().let { onRect(it.copy(x = it.x + dx.roundToInt(), y = it.y + dy.roundToInt())) } },
            onDragEnd = {
                val r = rect()
                val (x, y) = geometry.parkBall(r.x + r.width / 2, r.y + r.height / 2, ballPx)
                onRect(r.copy(x = x, y = y))
                settings.floatingBallX = x; settings.floatingBallY = y
            },
            onTap = { settings.floatingCollapsed = false },
        )
        return
    }

    var showAlpha by remember { mutableStateOf(false) }
    // While an edge is dragged a plain panel covers the mode screen, which keeps its old size until the finger lifts:
    // laying out the keys or the touchpad again on every frame is what makes a resize stutter. It stays composed, so
    // typed text and held modifier keys survive.
    var resizing by remember { mutableStateOf(false) }
    val colors = MaterialTheme.colorScheme
    Box(Modifier.fillMaxSize()) {
        Column(
            Modifier
                .fillMaxSize()
                .clip(RoundedCornerShape(20.dp))
                .background(colors.surfaceContainer)
                .border(1.dp, colors.outlineVariant, RoundedCornerShape(20.dp)),
        ) {
            // The drag handle lies under the title bar's buttons, not around them: a handle that wraps the buttons
            // takes over every touch at the first finger-down, and the buttons never see their tap finish.
            BoxWithConstraints(Modifier.fillMaxWidth().height(TitleBarHeight)) {
                val narrow = maxWidth < 185.dp + 120.dp * density.fontScale
                Box(
                    Modifier
                        .matchParentSize()
                        .windowDrag(onDrag = { dx, dy -> onRect(geometry.move(rect(), dx, dy)) }, onEnd = { saveExpanded(rect()) }),
                )
                // Each button would claim 48 dp otherwise, and the last ones drop off a narrow window.
                CompositionLocalProvider(LocalMinimumInteractiveComponentSize provides if (narrow) 36.dp else 40.dp) {
                    Row(
                        Modifier.fillMaxSize().padding(horizontal = 6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(2.dp),
                    ) {
                        Tab("触控板", MouseSarIcons.Touchpad.takeIf { narrow }, selected = !keyboard) { settings.floatingKeyboard = false }
                        Tab("键盘", MouseSarIcons.Keyboard.takeIf { narrow }, selected = keyboard) { settings.floatingKeyboard = true }
                        Box(Modifier.weight(1f))
                        TitleButton(MouseSarIcons.Expand, "回到 Mouse SAR 并关闭悬浮窗", onBackToApp)
                        TitleButton(MouseSarIcons.Opacity, "透明度") { showAlpha = !showAlpha }
                        TitleButton(MouseSarIcons.Minimize, "收起") {
                            val r = rect()
                            val (x, y) = geometry.parkBall(r.x + r.width / 2, r.y + r.height / 2, ballPx)
                            settings.floatingBallX = x; settings.floatingBallY = y
                            settings.floatingCollapsed = true
                        }
                        TitleButton(MouseSarIcons.Close, "关闭", onClose)
                    }
                }
            }
            if (showAlpha) {
                Row(Modifier.padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text("透明度", style = MaterialTheme.typography.labelMedium)
                    Slider(
                        value = settings.floatingAlpha,
                        onValueChange = { settings.floatingAlpha = it },
                        valueRange = AppSettings.MIN_FLOATING_ALPHA..1f,
                        modifier = Modifier.weight(1f).padding(start = 8.dp),
                    )
                }
            }
            Box(Modifier.weight(1f).fillMaxWidth().padding(start = 8.dp, end = 8.dp, bottom = 8.dp)) {
                Box(Modifier.fillMaxSize().holdSize(resizing)) {
                    if (keyboard) {
                        KeyboardScreen(onMessages = ConnectionManager::send, modifier = Modifier.fillMaxSize(), fitHeight = true)
                    } else {
                        TouchpadScreen(onMessages = ConnectionManager::send, modifier = Modifier.fillMaxSize(), compact = true)
                    }
                    ConnectionCover(onBackToApp)
                }
                if (resizing) ResizePlaceholder(rect())
            }
        }
        ResizeGrips(
            onResize = { edge, dx, dy ->
                resizing = true
                onRect(geometry.resize(rect(), edge, dx, dy))
            },
            onEnd = {
                resizing = false
                saveExpanded(rect())
            },
        )
    }
}

/** While [hold] is on, the content keeps the size it had before, whatever room it is given now. */
@Composable
private fun Modifier.holdSize(hold: Boolean): Modifier {
    val held = remember { arrayOfNulls<Constraints>(1) }
    return layout { measurable, constraints ->
        val placeable = measurable.measure(if (hold) held[0] ?: constraints else constraints.also { held[0] = it })
        layout(constraints.maxWidth, constraints.maxHeight) { placeable.place(0, 0) }
    }
}

/** Covers the mode screen while the window is being resized: cheap to lay out, and shows the size. */
@Composable
private fun ResizePlaceholder(rect: WindowRect) {
    val density = LocalDensity.current
    val (width, height) = with(density) { rect.width.toDp().value.roundToInt() to rect.height.toDp().value.roundToInt() }
    Box(
        Modifier
            .fillMaxSize()
            .clip(RoundedCornerShape(14.dp))
            .background(MaterialTheme.colorScheme.surfaceContainerHighest),
        contentAlignment = Alignment.Center,
    ) {
        Text("$width × $height", style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

/** Covers the controls when there is no connection, with a way back into the app. */
@Composable
private fun BoxScope.ConnectionCover(onBackToApp: () -> Unit) {
    val state by ConnectionManager.state.collectAsState()
    if (state is ConnectionManager.State.Connected) return
    Surface(Modifier.matchParentSize(), color = MaterialTheme.colorScheme.surfaceContainer.copy(alpha = 0.94f)) {
        Column(
            Modifier.fillMaxSize().padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            val text = when (val s = state) {
                is ConnectionManager.State.Reconnecting -> "与“${s.pc.name}”的连接断开了，正在重连…"
                is ConnectionManager.State.Connecting -> "正在连接 ${s.pcName}…"
                else -> "还没有连接电脑"
            }
            Text(text, textAlign = TextAlign.Center, style = MaterialTheme.typography.bodyMedium)
            if (state == ConnectionManager.State.Idle) {
                Button(onBackToApp, shapes = ButtonDefaults.shapes()) { Text("打开 Mouse SAR") }
            }
        }
    }
}

@Composable
private fun Tab(label: String, icon: ImageVector?, selected: Boolean, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    Surface(
        onClick = onClick,
        shape = CircleShape,
        color = if (selected) colors.secondaryContainer else colors.surfaceContainer,
        contentColor = if (selected) colors.onSecondaryContainer else colors.onSurfaceVariant,
    ) {
        if (icon != null) {
            Box(Modifier.size(36.dp), contentAlignment = Alignment.Center) { Icon(icon, label, Modifier.size(20.dp)) }
        } else {
            Text(label, Modifier.padding(horizontal = 12.dp, vertical = 6.dp), style = MaterialTheme.typography.labelLarge)
        }
    }
}

@Composable
private fun TitleButton(icon: ImageVector, description: String, onClick: () -> Unit) {
    Surface(
        onClick = onClick,
        shape = CircleShape,
        color = MaterialTheme.colorScheme.surfaceContainer,
        modifier = Modifier.semantics { contentDescription = description },
    ) {
        Box(Modifier.size(36.dp), contentAlignment = Alignment.Center) {
            Icon(icon, contentDescription = null, modifier = Modifier.size(20.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
private fun BoxScope.ResizeGrips(onResize: (ResizeEdge, Float, Float) -> Unit, onEnd: () -> Unit) {
    @Composable
    fun Modifier.grip(edge: ResizeEdge) = windowDrag(onDrag = { dx, dy -> onResize(edge, dx, dy) }, onEnd = { onEnd() })
    Box(Modifier.align(Alignment.CenterStart).padding(top = TitleBarHeight).width(EdgeGrip).fillMaxHeight().grip(ResizeEdge.Left))
    Box(Modifier.align(Alignment.CenterEnd).padding(top = TitleBarHeight).width(EdgeGrip).fillMaxHeight().grip(ResizeEdge.Right))
    Box(Modifier.align(Alignment.BottomCenter).height(EdgeGrip).fillMaxWidth().grip(ResizeEdge.Bottom))
    val corner = MaterialTheme.colorScheme.outline.copy(alpha = 0.6f)
    Box(
        Modifier.align(Alignment.BottomStart).size(CornerGrip).grip(ResizeEdge.BottomLeft)
            .padding(6.dp).clip(RoundedCornerShape(bottomStart = 14.dp)).border(2.dp, corner, RoundedCornerShape(bottomStart = 14.dp)),
    )
    Box(
        Modifier.align(Alignment.BottomEnd).size(CornerGrip).grip(ResizeEdge.BottomRight)
            .padding(6.dp).clip(RoundedCornerShape(bottomEnd = 14.dp)).border(2.dp, corner, RoundedCornerShape(bottomEnd = 14.dp)),
    )
}

/** The collapsed 悬浮窗: the user's own 独立光标 on a ball, faded while there is no connection. */
@Composable
internal fun Ball(onDrag: (Float, Float) -> Unit, onDragEnd: () -> Unit, onTap: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    val settings = AppSettings.get(LocalContext.current)
    val connected = ConnectionManager.state.collectAsState().value is ConnectionManager.State.Connected
    Box(
        Modifier
            .fillMaxSize()
            .alpha(if (connected) 1f else 0.6f)
            .clip(CircleShape)
            .background(Brush.radialGradient(listOf(colors.surfaceContainerHighest, colors.surfaceContainer)))
            .border(1.dp, colors.outlineVariant, CircleShape)
            .windowDrag(onDrag = onDrag, onEnd = { moved -> if (moved) onDragEnd() else onTap() }, slopPx = 12f),
        contentAlignment = Alignment.Center,
    ) {
        // The user's own 独立光标, its glow filling the ball.
        val look = settings.cursorAppearance
        Canvas(Modifier.fillMaxSize().semantics { contentDescription = "展开悬浮窗" }) {
            val arrow = size.minDimension * 0.4f
            val shape = CursorShape.path(arrow)
            drawIntoCanvas { canvas ->
                with(canvas.nativeCanvas) {
                    save()
                    translate(center.x - CursorShape.CENTRE_X * arrow, center.y - CursorShape.CENTRE_Y * arrow)
                    drawCursorGlow(shape, arrow, 1.dp.toPx(), look)
                    drawCursorArrow(shape, arrow, look)
                    restore()
                }
            }
        }
    }
}

private class DragTracker {
    var lastX = 0f
    var lastY = 0f
    var startX = 0f
    var startY = 0f
    var moving = false
    var moved = false
}

/**
 * Drags the window itself. Uses the raw screen coordinates of the touch: the window moves under the finger, so
 * coordinates relative to the window would chase themselves. Movement below [slopPx] is ignored until exceeded;
 * [onEnd] is told whether the finger moved at all (else it was a tap).
 */
@OptIn(ExperimentalComposeUiApi::class)
@Composable
private fun Modifier.windowDrag(onDrag: (dx: Float, dy: Float) -> Unit, onEnd: (moved: Boolean) -> Unit, slopPx: Float = 0f): Modifier {
    val tracker = remember { DragTracker() }
    val drag by rememberUpdatedState(onDrag)
    val end by rememberUpdatedState(onEnd)
    return pointerInteropFilter { event ->
        with(tracker) {
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    startX = event.rawX; startY = event.rawY
                    lastX = startX; lastY = startY
                    moving = slopPx == 0f
                    moved = false
                }
                MotionEvent.ACTION_MOVE -> {
                    if (!moving && (abs(event.rawX - startX) > slopPx || abs(event.rawY - startY) > slopPx)) moving = true
                    if (moving && (event.rawX != lastX || event.rawY != lastY)) {
                        moved = true
                        drag(event.rawX - lastX, event.rawY - lastY)
                        lastX = event.rawX; lastY = event.rawY
                    }
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> end(moved)
            }
        }
        true
    }
}

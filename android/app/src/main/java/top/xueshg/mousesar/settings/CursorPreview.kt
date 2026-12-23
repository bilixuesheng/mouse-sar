package top.xueshg.mousesar.settings

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.core.protocol.CursorAppearance
import top.xueshg.mousesar.core.protocol.CursorLabel
import top.xueshg.mousesar.ui.CursorFigure
import top.xueshg.mousesar.ui.CursorMotion
import kotlin.math.exp
import kotlin.math.sin

/**
 * 鼠标预览: the 独立光标 as the PC draws it, live: it drifts around on its own (showing the sway and motion blur) and
 * clicks now and then; drag it to try it yourself, tap to click. Half light, half dark, like real desktops.
 */
@Composable
fun CursorPreview(look: CursorAppearance, label: String?, labelLook: CursorLabel, modifier: Modifier = Modifier) {
    val density = LocalDensity.current
    val figure = remember(look, labelLook, density) {
        with(density) { CursorFigure(26.dp.toPx() * look.sizePercent / 100f, 1.dp.toPx(), look, labelLook = labelLook) }
    }
    val sim = remember { PreviewMotion() }
    val tick = remember { mutableFloatStateOf(0f) }

    LaunchedEffect(Unit) {
        var last = withFrameNanos { it }
        while (true) {
            withFrameNanos { now ->
                sim.step((now - last) / 1e9f, now / 1e9f)
                last = now
                tick.floatValue = now / 1e9f
            }
        }
    }

    Canvas(
        modifier
            .fillMaxWidth()
            .height(190.dp)
            .clip(RoundedCornerShape(24.dp))
            .pointerInput(Unit) {
                detectDragGestures(
                    onDragStart = { sim.grab(it.x, it.y) },
                    onDragEnd = { sim.release() },
                    onDragCancel = { sim.release() },
                ) { change, _ -> sim.dragTo(change.position.x, change.position.y) }
            }
            .pointerInput(Unit) { detectTapGestures { sim.click(it.x, it.y) } },
    ) {
        tick.floatValue // redraw every frame
        sim.bounds(size.width, size.height)
        drawRect(Brush.horizontalGradient(0f to Color(0xFFECEFF4), 0.5f to Color(0xFFECEFF4), 0.5f to Color(0xFF202228), 1f to Color(0xFF202228)))
        drawIntoCanvas { canvas ->
            figure.drawMoving(canvas.nativeCanvas, sim.motion, label, tick.floatValue)
        }
    }
}

/**
 * Moves the preview's cursor: wanders on a figure-eight by itself, follows the finger while dragged. The box stands for a
 * screen [SCREEN_WIDTH] pixels wide, so crossing it takes as long as crossing a PC's at the same speed, and leans as far.
 */
private class PreviewMotion {
    val motion = CursorMotion()
    private var x = 0f
    private var y = 0f
    private var width = 0f
    private var height = 0f
    private var wander = 0f
    private var dragging = false
    private var lastTouch = -10f
    private var now = 0f
    private var nextAutoClick = 2.4f

    fun bounds(w: Float, h: Float) {
        if (width == 0f) jumpTo(w * 0.3f, h * 0.35f)
        width = w
        height = h
    }

    fun step(dt: Float, time: Float) {
        now = time
        if (dt <= 0f || width == 0f) return
        if (!dragging && now - lastTouch > 2.5f) {
            wander += dt
            val tx = width * (0.5f + 0.34f * sin(wander * 1.8f))
            val ty = height * (0.42f + 0.22f * sin(wander * 3.6f))
            // Glides over from wherever the finger left it.
            val k = 1 - exp(-dt * 8)
            x += (tx - x) * k
            y += (ty - y) * k
            if (now > nextAutoClick) {
                motion.click()
                nextAutoClick = now + 2.4f
            }
        }
        motion.step(dt, x, y, SCREEN_WIDTH / width)
    }

    /** Places the cursor without counting it as movement. */
    private fun jumpTo(px: Float, py: Float) {
        x = px
        y = py
        motion.jumpTo(px, py)
    }

    fun grab(px: Float, py: Float) { dragging = true; lastTouch = now; jumpTo(px, py) }
    fun dragTo(px: Float, py: Float) { lastTouch = now; x = px; y = py }
    fun release() { dragging = false; lastTouch = now }
    fun click(px: Float, py: Float) { lastTouch = now; jumpTo(px, py); motion.click() }

    private companion object {
        const val SCREEN_WIDTH = 1920f
    }
}

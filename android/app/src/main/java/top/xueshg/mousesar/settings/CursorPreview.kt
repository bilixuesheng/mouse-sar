package top.xueshg.mousesar.settings

import android.graphics.BlurMaskFilter
import android.graphics.Paint
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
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
import top.xueshg.mousesar.ui.CursorShape
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin

/**
 * 鼠标预览: the 独立光标 as the PC draws it, live: it drifts around on its own (showing the sway and motion blur) and
 * clicks now and then; drag it to try it yourself, tap to click. Half light, half dark, like real desktops.
 */
@Composable
fun CursorPreview(look: CursorAppearance, label: String?, modifier: Modifier = Modifier) {
    val density = LocalDensity.current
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
            with(density) { drawCursor(canvas.nativeCanvas, sim, 26.dp.toPx() * look.sizePercent / 100f, 1.dp.toPx(), look, label) }
        }
    }
}

/** The longest streak, in cursor sizes (CursorVisual.MaxBlurSizes on the PC). */
private const val MAX_BLUR_SIZES = 1.8f

private fun drawCursor(
    canvas: android.graphics.Canvas, sim: PreviewMotion, size: Float, dp: Float, look: CursorAppearance, label: String?,
) {
    val shape = CursorShape.path(size)
    val strength = look.glowStrength.coerceIn(0, 100) / 100f
    val glowColor = 0xFF000000.toInt() or look.glowRgb
    val scale = sim.clickScale()

    fun drawAt(dx: Float, dy: Float, alpha: Float, full: Boolean) {
        canvas.save()
        canvas.translate(sim.x + dx, sim.y + dy)
        canvas.rotate(sim.angle)
        canvas.scale(scale, scale)
        if (full) {
            // Soft drop shadow, then the glow, both blurred copies of the shape.
            val shadow = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                color = 0x6B000000; maskFilter = BlurMaskFilter(3.5f * dp, BlurMaskFilter.Blur.NORMAL)
            }
            canvas.translate(0f, 2f * dp)
            canvas.drawPath(shape, shadow)
            canvas.translate(0f, -2f * dp)
            if (strength > 0f) {
                // Like Codex: a wide, soft halo (a Gaussian, as measured on Codex's cursor) centred on the arrow.
                val cx = CursorShape.GLOW_X * size
                val cy = CursorShape.GLOW_Y * size
                val reach = CursorShape.GLOW_REACH * size
                val peak = CursorShape.GLOW_PEAK * strength * 255
                val stops = FloatArray(9) { it / 8f }
                val colors = stops.map { t -> ((CursorShape.glowFalloff(t * CursorShape.GLOW_REACH) * peak).toInt() shl 24) or look.glowRgb }.toIntArray()
                canvas.drawCircle(cx, cy, reach, Paint(Paint.ANTI_ALIAS_FLAG).apply {
                    shader = RadialGradient(cx, cy, reach, colors, stops, Shader.TileMode.CLAMP)
                })
            }
        }
        canvas.drawPath(shape, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFF0C0C10.toInt(); this.alpha = (255 * alpha).toInt() })
        canvas.drawPath(shape, Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.STROKE; strokeWidth = CursorShape.EDGE_WIDTH * size; strokeJoin = Paint.Join.ROUND
            color = 0xFF000000.toInt() or look.edgeRgb; this.alpha = (255 * alpha).toInt()
        })
        canvas.restore()
    }

    // Motion blur: fading copies along the last 28 ms of travel, then the cursor itself.
    val (bx, by) = sim.blur(MAX_BLUR_SIZES * size)
    val samples = if (abs(bx) + abs(by) > 2f) 9 else 0
    for (k in samples downTo 1) {
        val t = k / samples.toFloat()
        drawAt(-bx * t, -by * t, 0.16f * (1 - t * 0.7f), full = false)
    }
    drawAt(0f, 0f, 1f, full = true)

    if (label != null) {
        val text = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFFFFFFFF.toInt(); textSize = 12f * dp; typeface = Typeface.DEFAULT_BOLD }
        val x = sim.x + 0.72f * size
        val y = sim.y + 0.98f * size
        val w = text.measureText(label) + 14f * dp
        val h = 20f * dp
        val pill = RectF(x, y, x + w, y + h)
        canvas.drawRoundRect(pill, h / 2, h / 2, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xE1121216.toInt() })
        canvas.drawRoundRect(pill, h / 2, h / 2, Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.STROKE; strokeWidth = 1.2f * dp; color = glowColor; alpha = (255 * maxOf(0.4f, strength)).toInt()
        })
        canvas.drawText(label, x + 7f * dp, y + h / 2 + 4.2f * dp, text)
    }
}

/**
 * The preview cursor's motion: wanders on a figure-eight by itself, follows the finger while dragged. Tilt and blur
 * look as on the PC: lean into horizontal speed on a damped spring, a streak as long relative to the cursor. This box
 * is much smaller than a PC screen, so the same streak takes a longer exposure here.
 */
private class PreviewMotion {
    var x = 0f; var y = 0f
    var angle = 0f
    private var vx = 0f; private var vy = 0f
    private var lastX = 0f; private var lastY = 0f
    private var angularVelocity = 0f
    private var width = 0f; private var height = 0f
    private var wander = 0f
    private var dragging = false
    private var lastTouch = -10f
    private var clickAt = -10f
    private var now = 0f
    private var nextAutoClick = 2.4f

    fun bounds(w: Float, h: Float) {
        if (width == 0f) jumpTo(w * 0.3f, h * 0.35f)
        width = w; height = h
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
            x += (tx - x) * k; y += (ty - y) * k
            if (now > nextAutoClick) { clickAt = now; nextAutoClick = now + 2.4f }
        }
        // Speed is what the cursor covered since the last frame, lightly smoothed: a finger held still means no speed.
        val k = 1 - exp(-dt * 60)
        vx += ((x - lastX) / dt - vx) * k; vy += ((y - lastY) / dt - vy) * k
        lastX = x; lastY = y
        // Tilt spring, with the PC's CursorField constants. The box stands for a 1920 px wide screen, so crossing it
        // takes as long as crossing a PC screen at the same speed, and leans as far.
        val pcPxPerMs = vx / width * SCREEN_WIDTH / 1000f
        val target = (pcPxPerMs * TILT_PER_SPEED).coerceIn(-MAX_TILT, MAX_TILT)
        var left = min(dt, 0.1f)
        while (left > 0f) {
            val h = min(0.004f, left)
            val a = OMEGA * OMEGA * (target - angle) - 2f * DAMPING * OMEGA * angularVelocity
            angularVelocity += a * h
            angle += angularVelocity * h
            left -= h
        }
    }

    /** Places the cursor without counting it as movement. */
    private fun jumpTo(px: Float, py: Float) { x = px; y = py; lastX = px; lastY = py; vx = 0f; vy = 0f }

    fun grab(px: Float, py: Float) { dragging = true; lastTouch = now; jumpTo(px, py) }
    fun dragTo(px: Float, py: Float) { lastTouch = now; x = px; y = py }
    fun release() { dragging = false; lastTouch = now }
    fun click(px: Float, py: Float) { lastTouch = now; jumpTo(px, py); clickAt = now }

    /** Blur vector in pixels: speed (px/s) over a 28 ms exposure, at most [limit] long. */
    fun blur(limit: Float): Pair<Float, Float> {
        val length = hypot(vx, vy) * 0.028f
        val k = 0.028f * min(1f, limit / max(length, 1e-3f))
        return vx * k to vy * k
    }

    private companion object {
        // Same as CursorField on the PC: degrees per px/ms, the limit, and the spring.
        const val TILT_PER_SPEED = 14f
        const val MAX_TILT = 35f
        const val OMEGA = 14f
        const val DAMPING = 0.36f
        const val SCREEN_WIDTH = 1920f
    }

    /** 1 → 0.78 → 1 over 220 ms after a click. */
    fun clickScale(): Float {
        val p = (now - clickAt) / 0.22f
        return if (p in 0f..1f) 1f - 0.22f * sin(PI.toFloat() * p) else 1f
    }
}

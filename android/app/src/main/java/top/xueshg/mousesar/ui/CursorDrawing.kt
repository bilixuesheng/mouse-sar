package top.xueshg.mousesar.ui

import android.graphics.BlurMaskFilter
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import top.xueshg.mousesar.core.protocol.CursorAppearance
import top.xueshg.mousesar.core.protocol.CursorLabel
import top.xueshg.mousesar.core.protocol.CursorStyle
import kotlin.math.abs

/**
 * A 独立光标 ready to draw as the PC does, tip at the origin, one unit (the arrow's height) being [size] pixels; [dp] is
 * one dp in pixels. Keep it as long as it looks the same: getting it ready takes longer than drawing it.
 */
class CursorFigure(
    private val size: Float, private val dp: Float, private val look: CursorAppearance, private val style: CursorStyle = CursorStyle.Arrow,
    private val labelLook: CursorLabel = CursorLabel(100),
) {
    /** What a dp is for the label: as much smaller or bigger than the cursor (at its normal size) as on the PC. */
    private val labelDp = size * 100 / look.sizePercent / PC_UNIT * labelLook.sizePercent / 100
    private val shape = CursorShape.path(size, style)
    private val edgeColor = OPAQUE or look.edgeRgb
    private val glowColor = OPAQUE or look.glowRgb
    private val strength = look.glowStrength.coerceIn(0, 100) / 100f
    private val shadow = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0x6B000000; maskFilter = BlurMaskFilter(3.5f * dp, BlurMaskFilter.Blur.NORMAL)
    }

    // Like Codex: a wide, soft halo (a Gaussian, as measured on Codex's cursor) centred on the arrow.
    private val glowX = CursorShape.GLOW_X * size
    private val glowY = CursorShape.GLOW_Y * size
    private val glow = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        val stops = FloatArray(9) { it / 8f }
        val peak = CursorShape.GLOW_PEAK * strength * 255
        val colors = stops.map { t -> ((CursorShape.glowFalloff(t * CursorShape.GLOW_REACH) * peak).toInt() shl 24) or look.glowRgb }.toIntArray()
        shader = RadialGradient(glowX, glowY, CursorShape.GLOW_REACH * size, colors, stops, Shader.TileMode.CLAMP)
    }
    private val body = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFF0C0C10.toInt() }
    private val edge = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE; strokeWidth = CursorShape.EDGE_WIDTH * size; strokeJoin = Paint.Join.ROUND; color = edgeColor
    }

    /** The drop shadow and the glow. */
    fun drawGlow(canvas: Canvas) {
        canvas.translate(0f, 2f * dp)
        canvas.drawPath(shape, shadow)
        canvas.translate(0f, -2f * dp)
        if (strength > 0f) canvas.drawCircle(glowX, glowY, CursorShape.GLOW_REACH * size, glow)
    }

    /** The cursor itself, black with its edge. */
    fun draw(canvas: Canvas, alpha: Float = 1f) {
        body.alpha = (255 * alpha).toInt()
        edge.alpha = body.alpha
        canvas.drawPath(shape, body)
        canvas.drawPath(shape, edge)
    }

    /**
     * All of it where and as [motion] says, with the device name [label] beside it, if any. [scale]: pixels here for one of
     * the motion's.
     */
    fun drawMoving(canvas: Canvas, motion: CursorMotion, label: String?, seconds: Float, scale: Float = 1f) {
        val x = motion.x * scale
        val y = motion.y * scale
        fun at(dx: Float, dy: Float, draw: () -> Unit) {
            canvas.save()
            canvas.translate(x + dx, y + dy)
            canvas.rotate(motion.angle)
            canvas.scale(motion.clickScale, motion.clickScale)
            draw()
            canvas.restore()
        }

        // Motion blur: fading copies along the last stretch, then the cursor itself.
        val (bx, by) = motion.streak(MAX_STREAK * size / scale).let { it.first * scale to it.second * scale }
        val samples = if (abs(bx) + abs(by) > 2f) 9 else 0
        for (k in samples downTo 1) {
            val t = k / samples.toFloat()
            at(-bx * t, -by * t) { draw(canvas, 0.16f * (1 - t * 0.7f)) }
        }
        at(0f, 0f) {
            drawGlow(canvas)
            draw(canvas)
            canvas.scale(size, size)
            CursorShape.drawMarks(canvas, style, edgeColor, glowColor, seconds)
        }
        if (label != null) drawLabel(canvas, label, x + 0.72f * size, y + 0.98f * size)
    }

    private fun drawLabel(canvas: Canvas, label: String, x: Float, y: Float) {
        val dp = labelDp
        val fill = labelLook.fillRgb
        // Dark letters on a light label. The PC (CursorPainter.cs) decides alike.
        val brightness = (299 * (fill shr 16 and 0xFF) + 587 * (fill shr 8 and 0xFF) + 114 * (fill and 0xFF)) / 1000
        val ink = if (brightness > 150) CursorLabel.DEFAULT_FILL else 0xFFFFFF
        val text = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = OPAQUE or ink; textSize = 12f * dp; typeface = Typeface.DEFAULT_BOLD }
        val h = 20f * dp
        val pill = RectF(x, y, x + text.measureText(label) + 14f * dp, y + h)
        canvas.drawRoundRect(pill, h / 2, h / 2, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xE1000000.toInt() or fill })
        canvas.drawRoundRect(pill, h / 2, h / 2, Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.STROKE; strokeWidth = 1.2f * dp; color = glowColor; alpha = (255 * maxOf(0.4f, strength)).toInt()
        })
        canvas.drawText(label, x + 7f * dp, y + h / 2 + 4.2f * dp, text)
    }

    private companion object {
        const val OPAQUE = 0xFF000000.toInt()

        /** The arrow's height on the PC, in its dp (CursorArt.Unit). */
        const val PC_UNIT = 22f

        /** The longest streak, in cursor sizes (CursorVisual.MaxBlurSizes on the PC). */
        const val MAX_STREAK = 1.8f
    }
}

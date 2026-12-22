package top.xueshg.mousesar.ui

import android.graphics.BlurMaskFilter
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.Shader
import top.xueshg.mousesar.core.protocol.CursorAppearance

/** The 独立光标's drop shadow and glow, for an arrow [size] pixels big whose tip is at the origin; [dp] is one dp in pixels. */
fun Canvas.drawCursorGlow(shape: Path, size: Float, dp: Float, look: CursorAppearance) {
    val shadow = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0x6B000000; maskFilter = BlurMaskFilter(3.5f * dp, BlurMaskFilter.Blur.NORMAL)
    }
    translate(0f, 2f * dp)
    drawPath(shape, shadow)
    translate(0f, -2f * dp)
    val strength = look.glowStrength.coerceIn(0, 100) / 100f
    if (strength == 0f) return
    // Like Codex: a wide, soft halo (a Gaussian, as measured on Codex's cursor) centred on the arrow.
    val cx = CursorShape.GLOW_X * size
    val cy = CursorShape.GLOW_Y * size
    val reach = CursorShape.GLOW_REACH * size
    val peak = CursorShape.GLOW_PEAK * strength * 255
    val stops = FloatArray(9) { it / 8f }
    val colors = stops.map { t -> ((CursorShape.glowFalloff(t * CursorShape.GLOW_REACH) * peak).toInt() shl 24) or look.glowRgb }.toIntArray()
    drawCircle(cx, cy, reach, Paint(Paint.ANTI_ALIAS_FLAG).apply { shader = RadialGradient(cx, cy, reach, colors, stops, Shader.TileMode.CLAMP) })
}

/** The 独立光标's arrow itself, black with its edge, tip at the origin. */
fun Canvas.drawCursorArrow(shape: Path, size: Float, look: CursorAppearance, alpha: Float = 1f) {
    drawPath(shape, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFF0C0C10.toInt(); this.alpha = (255 * alpha).toInt() })
    drawPath(shape, Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE; strokeWidth = CursorShape.EDGE_WIDTH * size; strokeJoin = Paint.Join.ROUND
        color = 0xFF000000.toInt() or look.edgeRgb; this.alpha = (255 * alpha).toInt()
    })
}

package top.xueshg.mousesar.ui

import android.graphics.Path
import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.min

/**
 * The 独立光标 arrow, the same as the PC draws it (CursorArt.Dart): the shape the user picked (black fill, thick white
 * edge, a soft concave notch) turned to Codex's angle. Corners tip, right wing, notch, bottom wing, each with how far its
 * rounding reaches along the edge before and after it. One unit across, hotspot (the tip) at the origin.
 */
object CursorShape {
    private val points = floatArrayOf(-0.1211f, -0.1273f, 1.1253f, 0.3885f, 0.5705f, 0.5931f, 0.337f, 1.1344f)
    private val radii = floatArrayOf(0.3787f, 0.3893f, 0.4117f, 0.2956f, 0.0559f, 0.0637f, 0.2947f, 0.3957f)

    /** Middle (centroid) of the arrow (fractions of [path]'s size). */
    const val CENTRE_X = 0.394f
    const val CENTRE_Y = 0.41f

    /** Width of the edge stroke, centred on the outline, as a fraction of the size. */
    const val EDGE_WIDTH = 0.087f

    // The halo, as measured on Codex's cursor: a Gaussian of the glow colour centred a little up and left of the
    // arrow's middle, GLOW_SIGMA sizes wide, faded out by GLOW_REACH; GLOW_PEAK at full 发光强度. Same as the PC.
    const val GLOW_X = CENTRE_X - 0.11f
    const val GLOW_Y = CENTRE_Y - 0.09f
    const val GLOW_SIGMA = 1.74f
    const val GLOW_REACH = 3.6f
    const val GLOW_PEAK = 0.54f

    /** Halo strength (0..1) at [distance] sizes from its centre. */
    fun glowFalloff(distance: Float): Float {
        if (distance >= GLOW_REACH) return 0f
        val floor = exp(-(GLOW_REACH / GLOW_SIGMA).let { it * it })
        return (exp(-(distance / GLOW_SIGMA).let { it * it }) - floor) / (1 - floor)
    }

    /** The dart scaled to [size] pixels tall. */
    fun path(size: Float): Path {
        val n = points.size / 2
        val path = Path()
        fun x(i: Int) = points[(i % n) * 2] * size
        fun y(i: Int) = points[(i % n) * 2 + 1] * size
        fun along(from: Int, to: Int, distance: Float): Pair<Float, Float> {
            val (dx, dy) = x(to) - x(from) to y(to) - y(from)
            val t = min(distance / hypot(dx, dy), 0.5f)
            return x(from) + dx * t to y(from) + dy * t
        }
        for (i in 0 until n) {
            val start = along(i, i + n - 1, radii[2 * i] * size)
            val end = along(i, i + 1, radii[2 * i + 1] * size)
            if (i == 0) path.moveTo(start.first, start.second) else path.lineTo(start.first, start.second)
            path.quadTo(x(i), y(i), end.first, end.second)
        }
        path.close()
        return path
    }
}

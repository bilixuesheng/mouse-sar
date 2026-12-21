package top.xueshg.mousesar.ui

import android.graphics.Path
import kotlin.math.PI
import kotlin.math.acos
import kotlin.math.atan2
import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.sign
import kotlin.math.sin
import kotlin.math.tan

/**
 * The 独立光标 arrow, the same as the PC draws it (CursorArt.Dart): the shape the user picked (black fill, thick white
 * edge, a soft concave notch) turned to Codex's angle. Straight edges between corners rounded to circles: tip, right
 * wing, notch, bottom wing, and their radii. One unit across, hotspot (the tip) at the origin.
 */
object CursorShape {
    private val points = floatArrayOf(-0.1247f, -0.1299f, 1.1593f, 0.4f, 0.5595f, 0.5833f, 0.3463f, 1.1708f)
    private val radii = floatArrayOf(0.1221f, 0.1054f, 0.2101f, 0.1057f)

    /** Middle (centroid) of the arrow (fractions of [path]'s size). */
    const val CENTRE_X = 0.391f
    const val CENTRE_Y = 0.408f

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
        val path = Path()
        val n = radii.size
        fun direction(from: Int, to: Int): Pair<Float, Float> {
            val dx = points[to * 2] - points[from * 2]
            val dy = points[to * 2 + 1] - points[from * 2 + 1]
            return dx / hypot(dx, dy) to dy / hypot(dx, dy)
        }
        for (i in 0 until n) {
            val r = radii[i]
            val (ux, uy) = direction(i, (i + n - 1) % n)
            val (vx, vy) = direction(i, (i + 1) % n)
            val half = acos((ux * vx + uy * vy).coerceIn(-1f, 1f)) / 2
            // The circle touches both edges: its centre lies on the bisector, the arc turns by what the edges do not.
            val bisector = hypot(ux + vx, uy + vy)
            val cx = points[i * 2] + (ux + vx) / bisector * r / sin(half)
            val cy = points[i * 2 + 1] + (uy + vy) / bisector * r / sin(half)
            val reach = r / tan(half)
            val start = atan2(points[i * 2 + 1] + uy * reach - cy, points[i * 2] + ux * reach - cx).degrees()
            val sweep = (180f - (half * 2).degrees()) * sign(uy * vx - ux * vy)
            path.arcTo((cx - r) * size, (cy - r) * size, (cx + r) * size, (cy + r) * size, start, sweep, i == 0)
        }
        path.close()
        return path
    }

    private fun Float.degrees() = this * 180f / PI.toFloat()
}

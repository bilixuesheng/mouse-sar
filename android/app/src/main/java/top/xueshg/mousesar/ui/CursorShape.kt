package top.xueshg.mousesar.ui

import android.graphics.Path
import kotlin.math.hypot
import kotlin.math.min

/**
 * The 独立光标 arrow, the same as the PC draws it (CursorArt.Dart): fitted to the outline of Codex's cursor, one unit
 * across, hotspot (the visible tip) at the origin.
 */
object CursorShape {
    private val points = floatArrayOf(-0.1798f, -0.1921f, 1.0197f, 0.3042f, 0.5732f, 0.5822f, 0.2723f, 1.0252f)
    private val radii = floatArrayOf(0.5739f, 0.1778f, 0.1326f, 0.1398f)

    /** Middle of the arrow, where its halo is centred (fractions of [path]'s size). */
    const val CENTRE_X = 0.472f
    const val CENTRE_Y = 0.49f

    /** The dart scaled to [size] pixels tall. */
    fun path(size: Float): Path {
        val n = radii.size
        val path = Path()
        fun x(i: Int) = points[(i % n) * 2] * size
        fun y(i: Int) = points[(i % n) * 2 + 1] * size
        fun along(from: Int, to: Int, distance: Float): Pair<Float, Float> {
            val (dx, dy) = x(to) - x(from) to y(to) - y(from)
            val t = min(distance / hypot(dx, dy), 0.5f)
            return x(from) + dx * t to y(from) + dy * t
        }
        for (i in 0 until n) {
            val r = radii[i] * size
            val start = along(i, i + n - 1, r)
            val end = along(i, i + 1, r)
            if (i == 0) path.moveTo(start.first, start.second) else path.lineTo(start.first, start.second)
            path.quadTo(x(i), y(i), end.first, end.second)
        }
        path.close()
        return path
    }
}

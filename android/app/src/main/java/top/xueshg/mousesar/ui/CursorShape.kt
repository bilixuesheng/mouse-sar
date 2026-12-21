package top.xueshg.mousesar.ui

import android.graphics.Path
import kotlin.math.hypot
import kotlin.math.min

/**
 * The 独立光标 arrow, the same as the PC draws it (CursorArt.Dart), measured from Codex's cursor: a full rounded
 * triangle with a clearly curved-in back, edges one unit long, tip (the hotspot) at the origin.
 */
object CursorShape {
    private val points = floatArrayOf(0f, 0f, 0.946f, 0.326f, 0.413f, 0.435f, 0.276f, 0.961f)
    private val radii = floatArrayOf(0.11f, 0.21f, 0.18f, 0.21f)

    /** Middle of the arrow, where its halo is centred (fractions of [path]'s size). */
    const val CENTRE_X = 0.42f
    const val CENTRE_Y = 0.45f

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

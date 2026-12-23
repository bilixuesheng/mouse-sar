package top.xueshg.mousesar.ui

import android.graphics.Canvas
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import top.xueshg.mousesar.core.protocol.CursorStyle
import kotlin.math.PI
import kotlin.math.acos
import kotlin.math.asin
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.sign
import kotlin.math.sin
import kotlin.math.tan

/**
 * The 独立光标 in every style, with the same numbers as the PC draws it (CursorArt). The arrow: the shape the user picked (black fill, thick white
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

    /** The outline of [style], one unit being [size] pixels; the arrow is one unit tall. [drawMarks] goes on top. */
    fun path(size: Float, style: CursorStyle = CursorStyle.Arrow): Path {
        val path = Path().apply { fillType = Path.FillType.EVEN_ODD }
        when (style) {
            CursorStyle.IBeam -> path.addPolygon(
                floatArrayOf(-0.26f, -0.62f, 0.26f, -0.62f, 0.26f, -0.45f, STEM, -0.45f, STEM, 0.45f, 0.26f, 0.45f, 0.26f, 0.62f,
                    -0.26f, 0.62f, -0.26f, 0.45f, -STEM, 0.45f, -STEM, -0.45f, -0.26f, -0.45f),
                floatArrayOf(0.075f, 0.075f, 0.075f, 0.06f, 0.06f, 0.075f, 0.075f, 0.075f, 0.075f, 0.06f, 0.06f, 0.075f),
            )
            CursorStyle.Hand -> path.addPolygon(turned(hand, HAND_LEAN), handRadii)
            CursorStyle.Wait -> {
                path.addCircle(0f, 0f, 0.42f, Path.Direction.CW)
                path.addCircle(0f, 0f, 0.17f, Path.Direction.CW)
            }
            CursorStyle.Cross -> path.addPolygon(
                fourTimes(floatArrayOf(-STEM, -0.56f, STEM, -0.56f, STEM, -STEM)), repeated(4, 0.09f, 0.09f, 0.04f),
            )
            CursorStyle.UpArrow -> path.addPolygon(
                floatArrayOf(0f, -0.05f, 0.4f, 0.36f, STEM, 0.36f, STEM, 1.02f, -STEM, 1.02f, -STEM, 0.36f, -0.4f, 0.36f),
                floatArrayOf(0.05f, 0.055f, 0.03f, 0.09f, 0.09f, 0.03f, 0.055f),
            )
            CursorStyle.SizeNS -> path.addDoubleArrow(90f)
            CursorStyle.SizeWE -> path.addDoubleArrow(0f)
            CursorStyle.SizeNWSE -> path.addDoubleArrow(45f)
            CursorStyle.SizeNESW -> path.addDoubleArrow(135f)
            CursorStyle.SizeAll -> path.addPolygon(
                fourTimes(floatArrayOf(-STEM, -0.46f, -0.31f, -0.46f, 0f, -0.78f, 0.31f, -0.46f, STEM, -0.46f, STEM, -STEM)),
                repeated(4, 0.03f, 0.05f, 0.05f, 0.05f, 0.03f, 0.05f),
            )
            CursorStyle.No -> {
                // A disc with two half discs cut out, which leaves the ring and its bar.
                path.addCircle(0f, 0f, 0.46f, Path.Direction.CW)
                val bar = asin(STEM / 0.25f).degrees()
                for (side in intArrayOf(45, 225)) {
                    path.arcTo(-0.25f, -0.25f, 0.25f, 0.25f, side + bar, 180 - 2 * bar, true)
                    path.close()
                }
            }
            else -> {
                path.addPolygon(points, radii)
                if (style in badged) path.addCircle(BADGE_AT, BADGE_AT, BADGE_RADIUS, Path.Direction.CW)
            }
        }
        path.transform(Matrix().apply { setScale(size, size) })
        return path
    }

    /**
     * What lies on the black, on a canvas whose unit is the cursor's: the hand's fingers, the mark in a badge, and the arc
     * that turns while something is busy. [edge] and [glow] are the colours.
     */
    fun drawMarks(canvas: Canvas, style: CursorStyle, edge: Int, glow: Int, seconds: Float) {
        fun line(color: Int, width: Float) = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            this.style = Paint.Style.STROKE; strokeWidth = width; strokeCap = Paint.Cap.ROUND; strokeJoin = Paint.Join.ROUND; this.color = color
        }
        val fill = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = edge }
        val at = BADGE_AT
        when (style) {
            CursorStyle.Hand -> for (gap in fingerGaps) canvas.drawLines(turned(gap, HAND_LEAN), line(edge, 0.055f))
            CursorStyle.Wait -> canvas.drawArc(circle(0f, 0f, 0.295f), seconds * 360 % 360, 100f, false, line(glow, 0.09f))
            CursorStyle.AppStarting -> canvas.drawArc(circle(at, at, 0.15f), seconds * 360 % 360, 250f, false, line(glow, 0.075f))
            CursorStyle.Help -> {
                val hook = Path()
                hook.addArc(circle(at, at - 0.075f, 0.085f), 180f, 270f)
                hook.lineTo(at, at + 0.01f)
                hook.lineTo(at, at + 0.055f)
                canvas.drawPath(hook, line(edge, 0.062f))
                canvas.drawCircle(at, at + 0.15f, 0.038f, fill)
            }
            CursorStyle.Pin -> {
                val pin = Path().apply { fillType = Path.FillType.EVEN_ODD }
                pin.addArc(circle(at, at - 0.06f, 0.12f), 160f, 220f)
                pin.lineTo(at, at + 0.19f)
                pin.close()
                pin.addCircle(at, at - 0.06f, 0.045f, Path.Direction.CW)
                canvas.drawPath(pin, fill)
            }
            CursorStyle.Person -> {
                canvas.drawCircle(at, at - 0.08f, 0.075f, fill)
                canvas.drawArc(RectF(at - 0.14f, at + 0.02f, at + 0.14f, at + 0.28f), 180f, 180f, true, fill)
            }
            else -> Unit
        }
    }

    /** Those with a mark that turns. */
    fun moves(style: CursorStyle) = style == CursorStyle.Wait || style == CursorStyle.AppStarting

    /** A closed polygon whose corners are rounded to circles of the given radii (convex or concave alike). */
    private fun Path.addPolygon(points: FloatArray, radii: FloatArray) {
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
            arcTo(cx - r, cy - r, cx + r, cy + r, start, sweep, i == 0)
        }
        close()
    }

    private fun Path.addDoubleArrow(degrees: Float) = addPolygon(
        turned(
            floatArrayOf(-0.68f, 0f, -0.33f, -0.37f, -0.33f, -STEM, 0.33f, -STEM, 0.33f, -0.37f, 0.68f, 0f, 0.33f, 0.37f, 0.33f, STEM,
                -0.33f, STEM, -0.33f, 0.37f),
            degrees,
        ),
        repeated(2, 0.05f, 0.055f, 0.03f, 0.03f, 0.055f),
    )

    private fun turned(points: FloatArray, degrees: Float) = FloatArray(points.size).also { turned ->
        val sin = sin(degrees * PI.toFloat() / 180)
        val cos = cos(degrees * PI.toFloat() / 180)
        for (i in points.indices step 2) {
            turned[i] = points[i] * cos - points[i + 1] * sin
            turned[i + 1] = points[i] * sin + points[i + 1] * cos
        }
    }

    /** One arm of a cross, and the same turned to the other three sides. */
    private fun fourTimes(arm: FloatArray) = (0 until 4).map { turned(arm, it * 90f) }.reduce(FloatArray::plus)

    private fun repeated(times: Int, vararg radii: Float) = (0 until times).map { radii }.reduce(FloatArray::plus)

    private fun circle(x: Float, y: Float, radius: Float) = RectF(x - radius, y - radius, x + radius, y + radius)

    private fun Float.degrees() = this * 180f / PI.toFloat()

    /** Half the thickness of thin parts. The edge takes half its width from each side, and some black has to be left. */
    private const val STEM = 0.095f

    /** The badge beside the arrow: a disc of its own, so its mark reads at any size. */
    private const val BADGE_AT = 0.92f
    private const val BADGE_RADIUS = 0.3f
    private val badged = setOf(CursorStyle.AppStarting, CursorStyle.Help, CursorStyle.Pin, CursorStyle.Person)

    /** The index finger up, the knuckles of the others stepping down beside it, the thumb out; hotspot at the fingertip. */
    private val hand = floatArrayOf(-0.145f, -0.065f, 0.145f, -0.065f, 0.145f, 0.46f, 0.217f, 0.388f, 0.35f, 0.41f, 0.35f, 0.51f,
        0.422f, 0.438f, 0.555f, 0.46f, 0.555f, 0.58f, 0.627f, 0.508f, 0.76f, 0.53f, 0.76f, 0.95f, 0.63f, 1.36f, 0.07f, 1.36f, -0.12f, 1.05f,
        -0.47f, 0.69f, -0.31f, 0.48f, -0.145f, 0.66f)
    private val handRadii = floatArrayOf(
        0.141f, 0.141f, 0.015f, 0.12f, 0.1f, 0.015f, 0.12f, 0.1f, 0.015f, 0.12f, 0.1f, 0.4f, 0.19f, 0.19f, 0.3f, 0.118f, 0.118f, 0.05f,
    )
    private val fingerGaps = listOf(
        floatArrayOf(0.145f, 0.48f, 0.145f, 0.72f), floatArrayOf(0.35f, 0.53f, 0.35f, 0.74f), floatArrayOf(0.555f, 0.6f, 0.555f, 0.76f),
    )
    private const val HAND_LEAN = -10f
}

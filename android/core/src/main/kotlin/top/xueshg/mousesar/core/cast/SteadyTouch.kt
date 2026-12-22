package top.xueshg.mousesar.core.cast

import kotlin.math.hypot

/**
 * 触屏输入: takes the finger's unsteadiness out of what the 电脑端 is told. The whole of its screen is a few centimetres
 * here, so a millimetre is dozens of its pixels: a tap would turn into a drag, and of a double tap only two clicks in
 * different places would arrive. So a finger counts as where it landed until it has clearly moved, and the second tap of
 * a double tap as exactly where the first was.
 *
 * `x`, `y` are pixels of the view, which is what a finger's movements are measured in; `u`, `v` are the same place in
 * the picture (fractions), which may itself move in the view. Every call returns the `u`, `v` to pass on.
 *
 * @param slop how far a finger strays in a tap.
 */
class SteadyTouch(private val slop: Float) {
    /** [travel] is the furthest it has been from where it landed. */
    private class Finger(val x: Float, val y: Float, val time: Long, val anchor: Pair<Float, Float>, var travel: Float = 0f)

    private class Tap(val x: Float, val y: Float, val time: Long, val at: Pair<Float, Float>)

    private val fingers = HashMap<Long, Finger>()
    private var lastTap: Tap? = null

    fun land(id: Long, x: Float, y: Float, u: Float, v: Float, time: Long): Pair<Float, Float> {
        val again = lastTap?.takeIf { fingers.isEmpty() && time - it.time <= AGAIN_MILLIS && hypot(x - it.x, y - it.y) <= slop * NEARBY }
        lastTap = null
        return Finger(x, y, time, again?.at ?: (u to v)).also { fingers[id] = it }.anchor
    }

    fun move(id: Long, x: Float, y: Float, u: Float, v: Float): Pair<Float, Float> {
        val finger = fingers[id] ?: return u to v
        finger.travel = maxOf(finger.travel, hypot(x - finger.x, y - finger.y))
        // Past the slop it catches up with the finger over some way, rather than with a jump.
        val caughtUp = ((finger.travel - slop) / (slop * CATCH_UP)).coerceIn(0f, 1f)
        if (caughtUp == 1f) return u to v
        return finger.anchor.first + (u - finger.anchor.first) * caughtUp to finger.anchor.second + (v - finger.anchor.second) * caughtUp
    }

    fun lift(id: Long, x: Float, y: Float, u: Float, v: Float, time: Long): Pair<Float, Float> {
        val at = move(id, x, y, u, v)
        val finger = fingers.remove(id) ?: return at
        if (fingers.isEmpty() && finger.travel <= slop && time - finger.time <= TAP_MILLIS) lastTap = Tap(finger.x, finger.y, time, finger.anchor)
        return at
    }

    /** The fingers are gone without lifting. */
    fun clear() {
        fingers.clear()
        lastTap = null
    }

    private companion object {
        const val TAP_MILLIS = 400L

        /** From lifting to landing again. Windows wants both clicks within half a second. */
        const val AGAIN_MILLIS = 350L

        /** In slops. Closer than this a finger does not hit two things on purpose. */
        const val NEARBY = 2.5f
        const val CATCH_UP = 3f
    }
}

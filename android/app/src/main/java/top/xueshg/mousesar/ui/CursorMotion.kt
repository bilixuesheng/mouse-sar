package top.xueshg.mousesar.ui

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin

/**
 * How the 独立光标 looks while it moves, as on the PC (its CursorField has the same constants): it leans into horizontal
 * speed on a damped spring that sways past upright, leaves a streak, and dips when it clicks.
 */
class CursorMotion {
    var x = 0f
        private set
    var y = 0f
        private set

    /** Degrees around the tip, clockwise. */
    var angle = 0f
        private set
    private var vx = 0f
    private var vy = 0f
    private var angularVelocity = 0f
    private var sinceClick = Float.MAX_VALUE

    /** Nothing about it changes any more until it moves or clicks. */
    val resting get() = angle == 0f && vx == 0f && vy == 0f && sinceClick > CLICK_SECONDS

    /** Moves on to [toX], [toY] in [dt] seconds. [pcPixels]: how many pixels of the PC's screen one of these stands for. */
    fun step(dt: Float, toX: Float, toY: Float, pcPixels: Float) {
        if (dt <= 0f) return
        sinceClick += dt
        // Speed is what the cursor covered since the last frame, lightly smoothed: a finger held still means no speed.
        val k = 1 - exp(-dt * 60)
        vx += ((toX - x) / dt - vx) * k
        vy += ((toY - y) / dt - vy) * k
        x = toX
        y = toY
        val target = (vx * pcPixels / 1000f * TILT_PER_SPEED).coerceIn(-MAX_TILT, MAX_TILT)
        var left = min(dt, 0.1f)
        while (left > 0f) {
            val h = min(0.004f, left)
            val a = OMEGA * OMEGA * (target - angle) - 2f * DAMPING * OMEGA * angularVelocity
            angularVelocity += a * h
            angle += angularVelocity * h
            left -= h
        }
        if (hypot(vx, vy) < 1f) {
            vx = 0f
            vy = 0f
            if (abs(angle) < 0.05f && abs(angularVelocity) < 0.5f) {
                angle = 0f
                angularVelocity = 0f
            }
        }
    }

    /** Is there, without having moved. */
    fun jumpTo(toX: Float, toY: Float) {
        x = toX
        y = toY
        vx = 0f
        vy = 0f
    }

    fun click() {
        sinceClick = 0f
    }

    /** 1 → 0.78 → 1 after a click. */
    val clickScale: Float
        get() = if (sinceClick <= CLICK_SECONDS) 1f - 0.22f * sin(PI.toFloat() * sinceClick / CLICK_SECONDS) else 1f

    /**
     * The streak: what it covered in the last 28 ms, at most [limit] long. Twice the PC's time, as everything is smaller
     * here, but the cursor is not.
     */
    fun streak(limit: Float): Pair<Float, Float> {
        val length = hypot(vx, vy) * EXPOSURE_SECONDS
        val k = EXPOSURE_SECONDS * min(1f, limit / max(length, 1e-3f))
        return vx * k to vy * k
    }

    private companion object {
        /** Degrees per PC pixel/ms, the limit, and the spring. */
        const val TILT_PER_SPEED = 14f
        const val MAX_TILT = 35f
        const val OMEGA = 14f
        const val DAMPING = 0.36f
        const val CLICK_SECONDS = 0.22f
        const val EXPOSURE_SECONDS = 0.028f
    }
}

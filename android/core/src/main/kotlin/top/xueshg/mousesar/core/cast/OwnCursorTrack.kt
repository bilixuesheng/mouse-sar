package top.xueshg.mousesar.core.cast

import top.xueshg.mousesar.core.protocol.OwnCursor
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.hypot

/**
 * Where this 手机端's cursor is in the 投屏 picture right now: what the 电脑端 reported last, and the moves since then on
 * top. In 触屏输入 it is under the finger. When a report says something else than expected, it glides over. In pixels of the
 * display or window that is cast.
 *
 * The 独立光标 goes as far as it is told. The system's ([ofTheSystem]) goes further or less far, as its user has set the mouse
 * in Windows, which also lets it go further the faster it is moved: how far, the reports tell.
 */
class OwnCursorTrack(private val moves: MoveLog, private val ofTheSystem: Boolean = false) {
    /** How many pixels a move of one came to, lately. */
    private var speed = 1f

    /** The last report; null while there is no cursor to draw. */
    var last: OwnCursor? = null
        private set
    var x = 0f
        private set
    var y = 0f
        private set
    private var behindX = 0f
    private var behindY = 0f

    /** The finger it is under, as shares of the picture; for a moment also after that lifted. */
    private var finger: Pair<Float, Float>? = null
    private var sinceLifted: Float? = null

    /** Whether it is still gliding over to where it should be, or may have to. */
    val gliding get() = behindX != 0f || behindY != 0f || sinceLifted != null

    fun report(message: OwnCursor) {
        val before = last
        if (message.style == OwnCursor.NOTHING_TO_DRAW) {
            last = null
            letGo()
            return
        }
        val same = before != null && before.width == message.width && before.height == message.height
        if (!same) letGo()
        retarget(glide = same) {
            if (ofTheSystem && same) learnSpeed(before, message)
            last = message
        }
    }

    private fun learnSpeed(before: OwnCursor, now: OwnCursor) {
        val (askedX, askedY) = moves.between(before.moves, now.moves)
        val asked = hypot(askedX.toFloat(), askedY.toFloat())
        if (asked < ENOUGH_TO_LEARN || now.x <= 0 || now.y <= 0 || now.x >= now.width - 1 || now.y >= now.height - 1) return
        val wentX = now.x - before.x
        val wentY = now.y - before.y
        val along = (askedX * wentX + askedY * wentY) / asked
        val across = abs(askedX * wentY - askedY * wentX) / asked
        // Elsewhere than it was told to: somebody moves the mouse there.
        if (along <= 0f || across > along / 3) return
        speed += ((along / asked).coerceIn(SLOWEST, FASTEST) - speed) / 2
    }

    /**
     * The finger is at [at] now, as shares of the picture; null: there is none any more (or several, and the 电脑端 knows
     * what they mean). The cursor goes there at once. It stays a moment after the finger lifted: what the 电脑端 made of
     * the last of it is still to come.
     */
    fun touch(at: Pair<Float, Float>?) {
        if (last == null) return
        if (at == null) {
            if (finger != null && sinceLifted == null) sinceLifted = 0f
        } else {
            val landed = finger == null || sinceLifted != null
            sinceLifted = null
            if (landed) retarget(glide = true) { finger = at } else finger = at
            step(0f)
        }
    }

    /** On to [seconds] later. */
    fun step(seconds: Float) {
        sinceLifted = sinceLifted?.plus(seconds)
        if ((sinceLifted ?: 0f) > AFTER_LIFTING_SECONDS) retarget(glide = true) { letGo() }
        val (toX, toY) = target() ?: return
        val left = exp(-seconds / GLIDE_SECONDS)
        behindX *= left
        behindY *= left
        if (abs(behindX) + abs(behindY) < 0.5f) {
            behindX = 0f
            behindY = 0f
        }
        x = toX + behindX
        y = toY + behindY
    }

    /** Makes a [change] of where it should be; with [glide], it goes there from where it is. */
    private fun retarget(glide: Boolean, change: () -> Unit) {
        val from = if (glide) target()?.let { it.first + behindX to it.second + behindY } else null
        change()
        val (toX, toY) = target() ?: return
        behindX = if (from != null) from.first - toX else 0f
        behindY = if (from != null) from.second - toY else 0f
        x = toX + behindX
        y = toY + behindY
    }

    private fun target(): Pair<Float, Float>? {
        val report = last ?: return null
        finger?.let { (u, v) -> return u * report.width to v * report.height }
        return moves.after(report.moves, report.x, report.y, report.width, report.height, speed)
    }

    private fun letGo() {
        finger = null
        sinceLifted = null
    }

    private companion object {
        /** Time constant of the glide: most of the way in about the time the 电脑端 lets the cursor fly to a touch. */
        const val GLIDE_SECONDS = 0.07f

        /** So many pixels asked for since the last report, or rounding says more than the speed does. */
        const val ENOUGH_TO_LEARN = 8f

        /** Windows' slowest and fastest setting, the latter with its acceleration. */
        const val SLOWEST = 1 / 32f
        const val FASTEST = 14f

        /** Longer than the way there and back over a slow Wi-Fi, with the time between two reports. */
        const val AFTER_LIFTING_SECONDS = 0.25f
    }
}

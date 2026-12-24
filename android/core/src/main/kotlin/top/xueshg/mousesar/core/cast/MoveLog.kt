package top.xueshg.mousesar.core.cast

import top.xueshg.mousesar.core.protocol.OwnCursor

/**
 * The cursor moves asked for on one connection. The 电脑端 says how many of them are in the position it reports
 * ([OwnCursor.moves]); [after] puts the later ones on top, so the cursor is known without waiting for it to answer.
 * Moves are asked for on one thread and sent, some of them merged, on another.
 */
class MoveLog {
    private val sentX = IntArray(KEPT)
    private val sentY = IntArray(KEPT)
    private var count = 0
    private var waitingX = 0
    private var waitingY = 0

    @Synchronized
    fun asked(dx: Int, dy: Int) {
        waitingX += dx
        waitingY += dy
    }

    /** One RelativeMove went out, with what was asked for since the one before. */
    @Synchronized
    fun sent(dx: Int, dy: Int) {
        count++
        sentX[count % KEPT] = dx
        sentY[count % KEPT] = dy
        waitingX -= dx
        waitingY -= dy
    }

    /**
     * Where a cursor is that was at [x], [y] after [moves] of them, on a screen or window of [width] × [height]: goes
     * through the later ones as the 电脑端 will, which stops at each edge. [speed]: how many pixels it makes of one.
     */
    @Synchronized
    fun after(moves: Int, x: Int, y: Int, width: Int, height: Int, speed: Float = 1f): Pair<Float, Float> {
        var atX = x.toFloat()
        var atY = y.toFloat()
        fun move(dx: Int, dy: Int) {
            atX = (atX + dx * speed).coerceIn(0f, maxOf(0, width - 1).toFloat())
            atY = (atY + dy * speed).coerceIn(0f, maxOf(0, height - 1).toFloat())
        }
        for (i in count - later(moves) + 1..count) move(sentX[i % KEPT], sentY[i % KEPT])
        move(waitingX, waitingY)
        return atX to atY
    }

    /** What the moves after the first [from] came to, up to the first [to] of them. */
    @Synchronized
    fun between(from: Int, to: Int): Pair<Int, Int> {
        var x = 0
        var y = 0
        for (i in count - later(from) + 1..count - later(to)) {
            x += sentX[i % KEPT]
            y += sentY[i % KEPT]
        }
        return x to y
    }

    private fun later(moves: Int) = minOf((count - moves) and 0xFFFF, KEPT - 1, count)

    private companion object {
        /** Many more than ever are on their way at once. */
        const val KEPT = 4096
    }
}

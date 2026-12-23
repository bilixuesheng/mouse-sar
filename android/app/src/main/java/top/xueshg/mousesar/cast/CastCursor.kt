package top.xueshg.mousesar.cast

import androidx.compose.foundation.Canvas
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.channels.Channel
import top.xueshg.mousesar.core.cast.MoveLog
import top.xueshg.mousesar.core.cast.OwnCursorTrack
import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.CursorAppearance
import top.xueshg.mousesar.core.protocol.CursorLabel
import top.xueshg.mousesar.core.protocol.CursorStyle
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.OwnCursor
import top.xueshg.mousesar.core.protocol.RelativeMove
import top.xueshg.mousesar.ui.CursorFigure
import top.xueshg.mousesar.ui.CursorMotion
import top.xueshg.mousesar.ui.CursorShape
import kotlin.math.max
import kotlin.math.roundToInt

/**
 * This phone's 独立光标 over the 投屏 picture, drawn here instead of being part of the picture: it goes with the finger at
 * once, without the way to the 电脑端 and back as video. All of it on the main thread.
 */
internal class CastCursor(moves: MoveLog) {
    private val track = OwnCursorTrack(moves)
    private val motion = CursorMotion()
    private val wake = Channel<Unit>(Channel.CONFLATED)
    private var frame = 0L

    /** Whether there is one to draw. */
    var visible by mutableStateOf(false)
        private set
    private val turning get() = track.last?.let { CursorShape.moves(CursorStyle.of(it.style)) } == true

    /** Changes with every frame it has to be drawn anew. */
    private var drawn by mutableLongStateOf(0L)

    fun report(message: OwnCursor) {
        val appears = track.last == null
        track.report(message)
        visible = track.last != null
        if (appears) motion.jumpTo(track.x, track.y)
        wake.trySend(Unit)
    }

    /** What a finger just made of itself, on its way to the 电脑端. */
    fun sent(messages: List<Message>) {
        if (messages.any { it is ButtonDown }) click()
        else if (messages.any { it is RelativeMove }) wake.trySend(Unit)
    }

    /** Where a single finger in 触屏输入 is, as shares of the picture; null when there is none, or several. */
    fun touch(at: Pair<Float, Float>?) {
        if (at != null && !touched) motion.click()
        touched = at != null
        track.touch(at)
        wake.trySend(Unit)
    }

    private var touched = false

    private fun click() {
        motion.click()
        wake.trySend(Unit)
    }

    /** Keeps it moving; rests while nothing changes. */
    suspend fun run() {
        for (go in wake) {
            do {
                val busy = withFrameNanos { now ->
                    // After a rest: as if the frame before had been the last one.
                    val seconds = ((now - frame) / 1e9f).coerceIn(0.001f, 0.034f)
                    frame = now
                    val (x, y) = track.x to track.y
                    track.step(seconds)
                    // In the 电脑端's pixels, so that zooming the picture does not count as moving.
                    motion.step(seconds, track.x, track.y, 1f)
                    drawn = now
                    x != track.x || y != track.y || track.gliding || !motion.resting || turning
                }
            } while (busy)
        }
    }

    /** Draws it on the [picture] (left, top, width, height), at least [atLeast] pixels big at the normal 光标大小. */
    fun draw(canvas: android.graphics.Canvas, picture: FloatArray, look: CursorAppearance, label: String?, labelLook: CursorLabel, atLeast: Float, dp: Float) {
        val now = drawn // drawn again whenever this changes
        val screen = track.last ?: return
        val scale = picture[2] / screen.width
        // As big as on the 电脑端, whose display scaling goes with its resolution, but not too small to see.
        val size = max(atLeast, PC_SIZE * max(1f, screen.height / 1080f) * scale) * look.sizePercent / 100f
        canvas.save()
        canvas.translate(picture[0], picture[1])
        figure(Look(size.roundToInt(), dp, look, labelLook, CursorStyle.of(screen.style))).drawMoving(canvas, motion, label, now / 1e9f % 60, scale)
        canvas.restore()
    }

    private data class Look(val size: Int, val dp: Float, val appearance: CursorAppearance, val label: CursorLabel, val style: CursorStyle)

    private var ready: Pair<Look, CursorFigure>? = null

    private fun figure(look: Look): CursorFigure {
        ready?.takeIf { it.first == look }?.let { return it.second }
        return CursorFigure(look.size.toFloat(), look.dp, look.appearance, look.style, look.label).also { ready = look to it }
    }

    private companion object {
        /** The arrow's height on the 电脑端 at 100 %. */
        const val PC_SIZE = 22f
    }
}

/** [cursor] over the picture, which is at [pictureRect] (left, top, width, height) within this area. */
@Composable
internal fun CastCursorLayer(
    cursor: CastCursor, look: CursorAppearance, label: String?, labelLook: CursorLabel, pictureRect: () -> FloatArray?, modifier: Modifier,
) {
    LaunchedEffect(cursor) { cursor.run() }
    if (!cursor.visible) return
    Canvas(modifier.clipToBounds()) {
        val picture = pictureRect() ?: return@Canvas
        drawIntoCanvas { cursor.draw(it.nativeCanvas, picture, look, label, labelLook, SMALLEST.toPx(), 1.dp.toPx()) }
    }
}

private val SMALLEST = 15.dp

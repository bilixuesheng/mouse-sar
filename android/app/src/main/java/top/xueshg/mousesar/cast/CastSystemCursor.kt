package top.xueshg.mousesar.cast

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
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
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.OwnCursor
import top.xueshg.mousesar.core.protocol.RelativeMove
import top.xueshg.mousesar.core.protocol.SystemCursorAt
import top.xueshg.mousesar.core.protocol.SystemCursorShape
import kotlin.math.max

/**
 * The system cursor of the 电脑端 over the 投屏 picture while this phone moves it (接管光标), drawn here for the same reason as
 * [CastCursor], and looking as it does there. All of it on the main thread.
 */
internal class CastSystemCursor(moves: MoveLog) {
    private class Shape(val message: SystemCursorShape, val picture: Bitmap)

    private val track = OwnCursorTrack(moves, ofTheSystem = true)
    private val shapes = LinkedHashMap<Int, Shape?>()
    private val wake = Channel<Unit>(Channel.CONFLATED)
    private var frame = 0L

    /** The one to draw now; null when there is none. */
    private var shape by mutableStateOf<Shape?>(null)
    val visible get() = shape != null

    /** Changes with every frame it has to be drawn anew. */
    private var drawn by mutableLongStateOf(0L)

    /** Another look it can have. The 电脑端 counts on the last [SystemCursorShape.KEPT] being kept. */
    fun learn(message: SystemCursorShape) {
        shapes[message.id] = message.pixels()?.let { Shape(message, Bitmap.createBitmap(it, message.width, message.height, Bitmap.Config.ARGB_8888)) }
        if (shapes.size > SystemCursorShape.KEPT) shapes.remove(shapes.keys.first())
    }

    fun report(message: SystemCursorAt) {
        shape = shapes[message.shape]
        val style = if (message.shape == 0) OwnCursor.NOTHING_TO_DRAW else 0
        track.report(message.run { OwnCursor(x, y, width, height, moves, style) })
        wake.trySend(Unit)
    }

    /** What a finger just made of itself, on its way to the 电脑端. */
    fun sent(messages: List<Message>) {
        if (messages.any { it is RelativeMove }) wake.trySend(Unit)
    }

    /** Keeps it moving; rests while nothing changes. */
    suspend fun run() {
        for (go in wake) {
            do {
                withFrameNanos { now ->
                    track.step(((now - frame) / 1e9f).coerceIn(0.001f, 0.034f))
                    frame = now
                    drawn = now
                }
            } while (track.gliding)
        }
    }

    private val paint = Paint(Paint.FILTER_BITMAP_FLAG)
    private val place = RectF()

    /** Draws it on the [picture] (left, top, width, height), as big as on the 电脑端 but at least [atLeast] pixels high. */
    fun draw(canvas: Canvas, picture: FloatArray, atLeast: Float) {
        drawn // drawn again whenever this changes
        val now = shape ?: return
        val screen = track.last ?: return
        val scale = picture[2] / screen.width
        val size = max(scale * now.message.percent / 100f, atLeast / now.message.height)
        // The spot it points with is in the middle of the screen's pixel.
        val x = picture[0] + (track.x + 0.5f) * scale - (now.message.hotX + 0.5f) * size
        val y = picture[1] + (track.y + 0.5f) * scale - (now.message.hotY + 0.5f) * size
        place.set(x, y, x + now.message.width * size, y + now.message.height * size)
        canvas.drawBitmap(now.picture, null, place, paint)
    }
}

/** [cursor] over the picture, which is at [pictureRect] (left, top, width, height) within this area. */
@Composable
internal fun CastSystemCursorLayer(cursor: CastSystemCursor, pictureRect: () -> FloatArray?, modifier: Modifier) {
    LaunchedEffect(cursor) { cursor.run() }
    if (!cursor.visible) return
    Canvas(modifier.clipToBounds()) {
        val picture = pictureRect() ?: return@Canvas
        drawIntoCanvas { cursor.draw(it.nativeCanvas, picture, SMALLEST.toPx()) }
    }
}

/** For its whole picture, of which the arrow itself fills a little more than half. */
private val SMALLEST = 25.dp

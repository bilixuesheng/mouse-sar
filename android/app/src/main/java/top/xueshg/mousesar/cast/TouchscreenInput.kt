package top.xueshg.mousesar.cast

import androidx.compose.foundation.layout.Box
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Modifier
import androidx.compose.ui.input.pointer.changedToDownIgnoreConsumed
import androidx.compose.ui.input.pointer.changedToUpIgnoreConsumed
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.platform.LocalViewConfiguration
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.core.cast.SteadyTouch
import top.xueshg.mousesar.core.protocol.TouchContact
import top.xueshg.mousesar.core.protocol.TouchFrame
import top.xueshg.mousesar.core.protocol.TouchPhase
import top.xueshg.mousesar.touchesAtOnce

/**
 * 触屏输入: the picture is a touch screen. A finger that lands on the picture becomes a touch contact on the 电脑端
 * display, at the same spot even when the picture is zoomed or moved; it stays one (clamped to the picture's edges)
 * until it lifts. Up to ten fingers. Taps are steadied ([SteadyTouch]), so that two quick ones double-click. [pictureRect] says where the
 * picture is within this area right now; [onFinger] hears where a finger is that is alone, as shares of the picture.
 */
@Composable
internal fun TouchscreenInput(
    displayId: Int, pictureRect: () -> FloatArray?, onTouching: (Boolean) -> Unit, onFinger: (Pair<Float, Float>?) -> Unit, modifier: Modifier,
) {
    val currentRect by rememberUpdatedState(pictureRect)
    val currentTouching by rememberUpdatedState(onTouching)
    val currentFinger by rememberUpdatedState(onFinger)
    // Compose pointer id -> (contact id 0..9, last position sent).
    val fingers = remember { HashMap<Long, Pair<Int, Pair<Int, Int>>>() }
    val slop = LocalViewConfiguration.current.touchSlop
    val steady = remember(displayId, slop) { SteadyTouch(slop) }

    // Leaving 触屏输入 (or the screen) with fingers down must not leave them pressed on the 电脑端.
    DisposableEffect(displayId) {
        onDispose {
            if (fingers.isNotEmpty()) {
                val lifted = fingers.values.map { (id, at) -> TouchContact(id, TouchPhase.Up, at.first, at.second) }
                ConnectionManager.send(listOf(TouchFrame(displayId, lifted)))
                fingers.clear()
                steady.clear()
                currentTouching(false)
                currentFinger(null)
            }
        }
    }

    Box(
        modifier.touchesAtOnce(LocalView.current).pointerInput(displayId, steady) {
            awaitPointerEventScope {
                while (true) {
                    val event = awaitPointerEvent()
                    val rect = currentRect() ?: continue
                    val contacts = mutableListOf<TouchContact>()
                    for (change in event.changes) {
                        val pointer = change.id.value
                        val phase = when {
                            change.changedToDownIgnoreConsumed() -> TouchPhase.Down
                            change.changedToUpIgnoreConsumed() -> TouchPhase.Up
                            change.pressed -> TouchPhase.Move
                            else -> continue
                        }
                        val u = (change.position.x - rect[0]) / rect[2]
                        val v = (change.position.y - rect[1]) / rect[3]
                        if (phase == TouchPhase.Down) {
                            if (u !in 0f..1f || v !in 0f..1f) continue // landed outside the picture
                            val free = (0 until 10).firstOrNull { id -> fingers.values.none { it.first == id } } ?: continue
                            fingers[pointer] = free to (0 to 0)
                        }
                        val id = fingers[pointer]?.first ?: continue
                        val (x, y) = change.position
                        val (su, sv) = when (phase) {
                            TouchPhase.Down -> steady.land(pointer, x, y, u, v, change.uptimeMillis)
                            TouchPhase.Move -> steady.move(pointer, x, y, u, v)
                            TouchPhase.Up -> steady.lift(pointer, x, y, u, v, change.uptimeMillis)
                        }
                        val at = (su.coerceIn(0f, 1f) * 65535).toInt() to (sv.coerceIn(0f, 1f) * 65535).toInt()
                        contacts += TouchContact(id, phase, at.first, at.second)
                        if (phase == TouchPhase.Up) fingers.remove(pointer) else fingers[pointer] = id to at
                        change.consume()
                    }
                    if (contacts.isNotEmpty()) ConnectionManager.send(listOf(TouchFrame(displayId, contacts)))
                    currentTouching(fingers.isNotEmpty())
                    currentFinger(fingers.values.singleOrNull()?.second?.let { (x, y) -> x / 65535f to y / 65535f })
                }
            }
        },
    )
}

package top.xueshg.mousesar.cast

import android.content.res.Configuration
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.pointer.changedToDownIgnoreConsumed
import androidx.compose.ui.input.pointer.changedToUpIgnoreConsumed
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.core.cast.PictureTransform
import top.xueshg.mousesar.core.protocol.CastStarted
import top.xueshg.mousesar.core.protocol.TouchContact
import top.xueshg.mousesar.core.protocol.TouchFrame
import top.xueshg.mousesar.core.protocol.TouchPhase
import top.xueshg.mousesar.keyboard.KeyboardScreen

/** 触屏输入 and 键盘输入 over the 投屏 picture. */
@Composable
internal fun CastInputOverlay(
    input: CastInput,
    transform: PictureTransform,
    viewSize: IntSize,
    videoSize: IntSize?,
    started: CastStarted?,
    contentPadding: PaddingValues,
) {
    when (input) {
        CastInput.Touchscreen -> if (started != null && videoSize != null) {
            TouchscreenInput(started.displayId, transform, viewSize, videoSize)
        }
        CastInput.Keyboard -> KeyboardInput(contentPadding)
        CastInput.Touchpad -> Unit
    }
}

/**
 * 触屏输入: the picture is a touch screen. A finger that lands on the picture becomes a touch contact on the 电脑端
 * display, at the same spot even when the picture is zoomed or moved; it stays one (clamped to the picture's edges)
 * until it lifts. Up to ten fingers.
 */
@Composable
private fun TouchscreenInput(displayId: Int, transform: PictureTransform, viewSize: IntSize, videoSize: IntSize) {
    val currentTransform by rememberUpdatedState(transform)
    val currentView by rememberUpdatedState(viewSize)
    // Compose pointer id -> (contact id 0..9, last position sent).
    val fingers = remember { HashMap<Long, Pair<Int, Pair<Int, Int>>>() }

    // Leaving 触屏输入 (or the screen) with fingers down must not leave them pressed on the 电脑端.
    DisposableEffect(displayId) {
        onDispose {
            if (fingers.isNotEmpty()) {
                val lifted = fingers.values.map { (id, at) -> TouchContact(id, TouchPhase.Up, at.first, at.second) }
                ConnectionManager.send(listOf(TouchFrame(displayId, lifted)))
                fingers.clear()
            }
        }
    }

    Box(
        Modifier.fillMaxSize().pointerInput(displayId, videoSize) {
            awaitPointerEventScope {
                while (true) {
                    val event = awaitPointerEvent()
                    val view = currentView
                    val rect = currentTransform.pictureRect(
                        view.width.toFloat(), view.height.toFloat(), videoSize.width.toFloat(), videoSize.height.toFloat(),
                    )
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
                        val at = (u.coerceIn(0f, 1f) * 65535).toInt() to (v.coerceIn(0f, 1f) * 65535).toInt()
                        contacts += TouchContact(id, phase, at.first, at.second)
                        if (phase == TouchPhase.Up) fingers.remove(pointer) else fingers[pointer] = id to at
                        change.consume()
                    }
                    if (contacts.isNotEmpty()) ConnectionManager.send(listOf(TouchFrame(displayId, contacts)))
                }
            }
        },
    )
}

/**
 * 键盘输入: the 键盘模式 input panel laid over the lower part of the picture, so the picture stays visible above it.
 * Portrait shows the text box and function keys; landscape the full PC keyboard. With the phone's input method open
 * only the text box is left, and the panel shrinks to it.
 */
@Composable
private fun KeyboardInput(contentPadding: PaddingValues) {
    val landscape = LocalConfiguration.current.orientation == Configuration.ORIENTATION_LANDSCAPE
    val typing = WindowInsets.ime.getBottom(LocalDensity.current) > 0
    Box(Modifier.fillMaxSize().padding(contentPadding), contentAlignment = Alignment.BottomCenter) {
        KeyboardScreen(
            onMessages = ConnectionManager::send,
            fitHeight = true,
            fullKeyboard = landscape,
            modifier = Modifier
                .fillMaxWidth()
                .then(if (typing) Modifier else if (landscape) Modifier.fillMaxHeight(0.62f) else Modifier.height(300.dp))
                .padding(horizontal = 8.dp)
                .clip(RoundedCornerShape(20.dp))
                .background(MaterialTheme.colorScheme.surfaceContainer.copy(alpha = 0.88f))
                .padding(8.dp),
        )
    }
}

package top.xueshg.mousesar

import android.os.SystemClock
import android.view.View
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.pointer.PointerInputChange
import androidx.compose.ui.input.pointer.changedToDownIgnoreConsumed
import androidx.compose.ui.input.pointer.changedToUpIgnoreConsumed
import androidx.compose.ui.input.pointer.motionEventSpy
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChanged
import androidx.compose.runtime.collectAsState
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.style.TextAlign
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.connection.LowLatencyWifi
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.core.gesture.GestureRecognizer
import top.xueshg.mousesar.core.gesture.TouchAction
import top.xueshg.mousesar.core.gesture.TouchEvent
import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.ButtonUp
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.MouseButton
import top.xueshg.mousesar.core.protocol.MovedAt
import top.xueshg.mousesar.core.protocol.RelativeMove
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.ui.Buzz
import top.xueshg.mousesar.ui.LocalPageShown
import top.xueshg.mousesar.ui.buzz
import top.xueshg.mousesar.ui.shrinkWhile

/**
 * 触控板模式 screen: the touch area plus the 左键 / 中键 / 右键 buttons below it ([compact] makes them smaller,
 * for the 悬浮窗). Every outgoing message goes to [onMessages]; the phone vibrates on every click.
 */
@Composable
fun TouchpadScreen(onMessages: (List<Message>) -> Unit, modifier: Modifier = Modifier, compact: Boolean = false) {
    val view = LocalView.current
    val currentOnMessages by rememberUpdatedState(onMessages)
    val press: (List<Message>) -> Unit = remember(view) {
        { messages ->
            if (messages.any { it is ButtonDown }) view.buzz(Buzz.Key)
            currentOnMessages(messages)
        }
    }
    val gap = if (compact) 4.dp else 8.dp
    val outer = if (compact) 16.dp else 28.dp
    Column(modifier, verticalArrangement = Arrangement.spacedBy(gap)) {
        val colors = MaterialTheme.colorScheme
        TouchpadArea(
            onMessages,
            Modifier
                .weight(1f)
                .fillMaxWidth()
                .clip(RoundedCornerShape(outer))
                .background(Brush.verticalGradient(listOf(colors.surfaceContainerHigh, colors.surfaceContainer)))
                .drawBehind {
                    // A faint dot grid, like a real touchpad's texture.
                    val step = 22.dp.toPx()
                    val dot = colors.onSurfaceVariant.copy(alpha = 0.10f)
                    var y = step / 2
                    while (y < size.height) {
                        var x = step / 2
                        while (x < size.width) {
                            drawCircle(dot, 1.3.dp.toPx(), Offset(x, y))
                            x += step
                        }
                        y += step
                    }
                },
        ) {
            if (!compact) TouchpadHint()
        }
        Row(Modifier.fillMaxWidth().height(if (compact) 36.dp else 64.dp), horizontalArrangement = Arrangement.spacedBy(gap)) {
            MouseKey("左键", MouseButton.Left, press, Modifier.weight(1f), RoundedCornerShape(8.dp, 8.dp, 8.dp, outer))
            MouseKey("中键", MouseButton.Middle, press, Modifier.weight(0.6f), RoundedCornerShape(8.dp))
            MouseKey("右键", MouseButton.Right, press, Modifier.weight(1f), RoundedCornerShape(8.dp, 8.dp, outer, 8.dp))
        }
    }
}

@Composable
private fun TouchpadHint() {
    val state by ConnectionManager.state.collectAsState()
    val settings = AppSettings.get(LocalContext.current)
    val colors = MaterialTheme.colorScheme
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        if (state is ConnectionManager.State.Reconnecting) {
            Text("正在重连…", style = MaterialTheme.typography.titleMedium, color = colors.error.copy(alpha = 0.7f))
        }
        Text(
            listOfNotNull("轻点 左键", "双指轻点 右键", "双指滑动 滚动", "点两下按住 拖动".takeIf { settings.tapDrag }).joinToString("\n"),
            style = MaterialTheme.typography.bodySmall,
            color = colors.onSurfaceVariant.copy(alpha = 0.45f),
            textAlign = TextAlign.Center,
        )
    }
}

/**
 * 触控区: feeds raw pointer events into the 手势识别器 (with the user's 灵敏度 and 自然滚动) and forwards the resulting
 * messages; the phone vibrates when a tap or a drag is recognized. Draws nothing itself: callers give it a background,
 * or none to lay it over the 投屏 picture.
 */
@Composable
fun TouchpadArea(onMessages: (List<Message>) -> Unit, modifier: Modifier, content: @Composable () -> Unit = {}) {
    LowLatencyWifi()
    val settings = AppSettings.get(LocalContext.current)
    // Each 光标模式 has its own 灵敏度; 独立光标 also gets Mouse SAR's acceleration (Windows adds its own to 接管光标).
    val independent = settings.independentCursor
    val sensitivity = if (independent) settings.sensitivityIndependent else settings.sensitivityTakeover
    val density = LocalDensity.current.density
    val view = LocalView.current
    val send by rememberUpdatedState(onMessages)
    val recognizer = remember(sensitivity, independent, settings.naturalScroll, settings.scrollSpeed, settings.tapDrag, density, view) {
        // Distances in dp, so gestures take the same finger travel on every phone.
        GestureRecognizer(
            tapSlop = 9 * density,
            tapDrag = settings.tapDrag,
            scrollUnitsPerPx = 4.2f * settings.scrollSpeed / density,
            zoomStepPx = 22 * density,
            swipeStepPx = 28 * density,
            sensitivity = sensitivity,
            naturalScroll = settings.naturalScroll,
            acceleration = if (independent) 0.8f else 0f,
            onFeel = { view.buzz(Buzz.Key) },
        )
    }
    Box(
        modifier
            .touchesAtOnce(view)
            .pointerInput(recognizer, LocalPageShown.current) {
                try {
                    awaitPointerEventScope {
                        while (true) {
                            val deadline = recognizer.deadline
                            val event = if (deadline == null) {
                                awaitPointerEvent()
                            } else {
                                withTimeoutOrNull((deadline - SystemClock.uptimeMillis()).coerceAtLeast(1)) { awaitPointerEvent() }
                            }
                            val messages = event?.changes?.let { all -> all.flatMap { recognizer.onChange(it, alone = all.size == 1, timed = independent) } }
                                ?: recognizer.onTime(SystemClock.uptimeMillis())
                            if (messages.isNotEmpty()) send(messages)
                        }
                    }
                } finally {
                    // The page was left mid-drag: the button must not stay down on the 电脑端.
                    recognizer.cancel().let { if (it.isNotEmpty()) send(it) }
                }
            },
        contentAlignment = Alignment.Center,
    ) {
        content()
    }
}

/**
 * Fingers on this are told as soon as the touchscreen notices them. Android otherwise collects them for the next picture
 * on the phone's own screen, up to 16 ms later; a cursor on another screen has no use for that wait.
 */
@OptIn(ExperimentalComposeUiApi::class)
internal fun Modifier.touchesAtOnce(view: View): Modifier = motionEventSpy(view::requestUnbufferedDispatch)

/** What a finger did, [alone] on the touch area or not, and when it did so if [timed]. */
private fun GestureRecognizer.onChange(change: PointerInputChange, alone: Boolean, timed: Boolean): List<Message> {
    val action = when {
        change.changedToDownIgnoreConsumed() -> TouchAction.Down
        change.changedToUpIgnoreConsumed() -> TouchAction.Up
        change.positionChanged() -> TouchAction.Move
        else -> return emptyList()
    }
    change.consume()
    // The 电脑端 is told when the finger made each move of the 独立光标: some take longer to arrive than others.
    fun touched(at: Offset, millis: Long) = onTouch(TouchEvent(change.id.value.toInt(), action, at.x, at.y, millis))
        .flatMap { if (timed && it is RelativeMove) listOf(MovedAt(millis and 0xFFFFFFFFL), it) else listOf(it) }
    // Where it was meanwhile, if the phone was too busy to say so then. Of several fingers only where they are now: one
    // after the other they would seem to spread or pinch.
    val meanwhile = if (alone && action == TouchAction.Move) change.historical else emptyList()
    return meanwhile.flatMap { touched(it.position, it.uptimeMillis) } + touched(change.position, change.uptimeMillis)
}

/**
 * One physical-style mouse button: pressed while any finger that started on it stays down, so it can be held
 * while another finger drags on the touch area.
 */
@Composable
private fun MouseKey(
    label: String,
    button: MouseButton,
    onMessages: (List<Message>) -> Unit,
    modifier: Modifier,
    shape: RoundedCornerShape,
) {
    var pressed by remember { mutableStateOf(false) }
    val colors = MaterialTheme.colorScheme
    Box(
        modifier
            .fillMaxHeight()
            .pointerInput(button, LocalPageShown.current) {
                awaitEachGesture {
                    awaitFirstDown().consume()
                    pressed = true
                    onMessages(listOf(ButtonDown(button)))
                    try {
                        do {
                            val event = awaitPointerEvent()
                            event.changes.forEach { it.consume() }
                        } while (event.changes.any { it.pressed })
                    } finally {
                        pressed = false
                        onMessages(listOf(ButtonUp(button)))
                    }
                }
            }
            .shrinkWhile(pressed)
            .clip(shape)
            .background(if (pressed) colors.primaryContainer else colors.surfaceContainerHighest),
        contentAlignment = Alignment.Center,
    ) {
        Text(label, color = if (pressed) colors.onPrimaryContainer else colors.onSurfaceVariant)
    }
}

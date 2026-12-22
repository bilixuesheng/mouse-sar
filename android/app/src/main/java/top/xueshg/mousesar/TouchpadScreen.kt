package top.xueshg.mousesar

import android.view.HapticFeedbackConstants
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
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.pointer.changedToDownIgnoreConsumed
import androidx.compose.ui.input.pointer.changedToUpIgnoreConsumed
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChanged
import androidx.compose.runtime.collectAsState
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.platform.LocalContext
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
import top.xueshg.mousesar.settings.AppSettings

/**
 * 触控板模式 screen: the touch area plus the 左键 / 中键 / 右键 buttons below it ([compact] makes them smaller,
 * for the 悬浮窗). Every outgoing message goes to [onMessages]; the phone vibrates on every click (any [ButtonDown]).
 */
@Composable
fun TouchpadScreen(onMessages: (List<Message>) -> Unit, modifier: Modifier = Modifier, compact: Boolean = false) {
    val view = LocalView.current
    val currentOnMessages by rememberUpdatedState(onMessages)
    val send: (List<Message>) -> Unit = remember(view) {
        { messages ->
            if (messages.any { it is ButtonDown }) view.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            currentOnMessages(messages)
        }
    }
    val gap = if (compact) 4.dp else 8.dp
    val outer = if (compact) 16.dp else 28.dp
    Column(modifier, verticalArrangement = Arrangement.spacedBy(gap)) {
        val colors = MaterialTheme.colorScheme
        TouchpadArea(
            send,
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
            MouseKey("左键", MouseButton.Left, send, Modifier.weight(1f), RoundedCornerShape(8.dp, 8.dp, 8.dp, outer))
            MouseKey("中键", MouseButton.Middle, send, Modifier.weight(0.6f), RoundedCornerShape(8.dp))
            MouseKey("右键", MouseButton.Right, send, Modifier.weight(1f), RoundedCornerShape(8.dp, 8.dp, outer, 8.dp))
        }
    }
}

@Composable
private fun TouchpadHint() {
    val state by ConnectionManager.state.collectAsState()
    val settings = AppSettings.get(LocalContext.current)
    val colors = MaterialTheme.colorScheme
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        val (title, color) = when (val s = state) {
            is ConnectionManager.State.Connected -> s.pc.name to colors.onSurfaceVariant
            is ConnectionManager.State.Reconnecting -> "正在重连 ${s.pc.name}…" to colors.error
            else -> "未连接" to colors.onSurfaceVariant
        }
        Text(title, style = MaterialTheme.typography.titleMedium, color = color.copy(alpha = 0.55f))
        Text(
            (if (settings.independentCursor) "独立光标" else "接管光标") + " · 单指移动 · 轻点左键 · 双指滚动",
            style = MaterialTheme.typography.bodySmall,
            color = colors.onSurfaceVariant.copy(alpha = 0.45f),
        )
    }
}

/**
 * 触控区: feeds raw pointer events into the 手势识别器 (with the user's 灵敏度 and 自然滚动) and forwards the resulting
 * messages. Draws nothing itself: callers give it a background, or none to lay it over the 投屏 picture.
 */
@Composable
fun TouchpadArea(onMessages: (List<Message>) -> Unit, modifier: Modifier, content: @Composable () -> Unit = {}) {
    LowLatencyWifi()
    val settings = AppSettings.get(LocalContext.current)
    // Each 光标模式 has its own 灵敏度; 独立光标 also gets Mouse SAR's acceleration (Windows adds its own to 接管光标).
    val independent = settings.independentCursor
    val sensitivity = if (independent) settings.sensitivityIndependent else settings.sensitivityTakeover
    val recognizer = remember(sensitivity, independent, settings.naturalScroll) {
        GestureRecognizer(sensitivity = sensitivity, naturalScroll = settings.naturalScroll, acceleration = if (independent) 0.8f else 0f)
    }
    Box(
        modifier
            .pointerInput(recognizer) {
                awaitPointerEventScope {
                    while (true) {
                        val messages = awaitPointerEvent().changes.flatMap { change ->
                            val action = when {
                                change.changedToDownIgnoreConsumed() -> TouchAction.Down
                                change.changedToUpIgnoreConsumed() -> TouchAction.Up
                                change.positionChanged() -> TouchAction.Move
                                else -> return@flatMap emptyList()
                            }
                            change.consume()
                            recognizer.onTouch(
                                TouchEvent(change.id.value.toInt(), action, change.position.x, change.position.y, change.uptimeMillis),
                            )
                        }
                        if (messages.isNotEmpty()) onMessages(messages)
                    }
                }
            },
        contentAlignment = Alignment.Center,
    ) {
        content()
    }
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
            .clip(shape)
            .background(if (pressed) colors.primaryContainer else colors.surfaceContainerHighest)
            .pointerInput(button) {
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
            },
        contentAlignment = Alignment.Center,
    ) {
        Text(label, color = if (pressed) colors.onPrimaryContainer else colors.onSurfaceVariant)
    }
}

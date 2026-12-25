package top.xueshg.mousesar.keyboard

import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.wrapContentHeight
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextField
import androidx.compose.material3.TextFieldDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.LifecycleStartEffect
import top.xueshg.mousesar.core.keyboard.KeyboardTranslator
import top.xueshg.mousesar.core.keyboard.ModifierState
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.TextInput
import top.xueshg.mousesar.ui.Buzz
import top.xueshg.mousesar.ui.LocalPageShown
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.buzz
import top.xueshg.mousesar.ui.shrinkWhile

/**
 * What is in the text box and not sent yet. Lives as long as the app and not with a page, so going to another page and
 * back never loses it; the 键盘 page, the panel in 投屏 and the 悬浮窗 show the same text. Only in memory: it may be a password.
 */
private val unsent = mutableStateOf("")

/**
 * 键盘模式: text typed with the phone's input method is sent as Unicode text; key buttons send Windows virtual keys.
 * Portrait shows a row of common function and modifier keys; landscape (wider than tall) shows a full PC keyboard.
 * Modifiers: hold while pressing another key, tap once for the next key only, tap twice to lock.
 * While the phone's input method is open the keys make room for it: only the text box stays, right above it.
 * Self-contained: the host only forwards [onMessages] to the 电脑端. [fitHeight] squeezes the key rows into whatever
 * height is left (the 悬浮窗) instead of giving each row a comfortable height. [fullKeyboard] forces the full
 * PC keyboard (true) or the function-key rows (false) instead of choosing by the screen's shape. With [onClose] a
 * button beside the text box puts the keyboard away.
 */
@Composable
fun KeyboardScreen(
    onMessages: (List<Message>) -> Unit,
    modifier: Modifier = Modifier,
    fitHeight: Boolean = false,
    fullKeyboard: Boolean? = null,
    onClose: (() -> Unit)? = null,
) {
    val send by rememberUpdatedState(onMessages)
    val translator = remember { KeyboardTranslator() }
    var modifierStates by remember { mutableStateOf(KeyboardTranslator.MODIFIERS.associateWith { ModifierState.Off }) }
    var draft by unsent

    fun emit(messages: List<Message>) {
        if (messages.isNotEmpty()) send(messages)
        modifierStates = KeyboardTranslator.MODIFIERS.associateWith(translator::modifierState)
    }

    // Keys still down or locked must not stay so on the 电脑端 once this is out of sight.
    LifecycleStartEffect(translator) { onStopOrDispose { emit(translator.reset()) } }

    val keys = KeyActions(
        press = { emit(translator.press(it)) },
        release = { emit(translator.release(it)) },
        stateOf = { modifierStates[it] },
    )
    fun sendDraft() {
        if (draft.isEmpty()) return
        emit(listOf(TextInput(draft)))
        draft = ""
    }

    BoxWithConstraints(modifier) {
        val landscape = fullKeyboard ?: (maxWidth > maxHeight)
        val compact = landscape || fitHeight
        val typing = WindowInsets.ime.getBottom(LocalDensity.current) > 0
        Column(if (typing && fitHeight) Modifier else Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            // With room to spare the text box takes all of it, so the keys lie at the bottom, near the thumbs.
            DraftField(draft, { draft = it }, ::sendDraft, compact, onClose, if (compact) Modifier else Modifier.weight(1f))
            if (!typing) {
                val rows = if (landscape) FULL_KEYBOARD else FUNCTION_ROWS
                KeyRows(rows, keys, (if (compact) Modifier.weight(1f) else Modifier.height((rows.size * 56).dp)).fillMaxWidth())
            }
        }
    }
}

/** The text to send: a writing area with 发送 in its corner, or [compact] a single line with 发送 (and [onClose]) at its end. */
@Composable
private fun DraftField(
    text: String, onChange: (String) -> Unit, onSend: () -> Unit, compact: Boolean, onClose: (() -> Unit)?, modifier: Modifier,
) {
    val colors = MaterialTheme.colorScheme
    val field = @Composable { place: Modifier ->
        TextField(
            value = text,
            onValueChange = onChange,
            placeholder = { Text(if (compact) "输入文字，发到电脑上" else "用手机输入法输入，点发送打到电脑上") },
            singleLine = compact,
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
            keyboardActions = KeyboardActions(onSend = { onSend() }),
            colors = TextFieldDefaults.colors(
                focusedContainerColor = Color.Transparent, unfocusedContainerColor = Color.Transparent,
                focusedIndicatorColor = Color.Transparent, unfocusedIndicatorColor = Color.Transparent,
            ),
            modifier = place,
        )
    }
    val send = @Composable {
        FilledIconButton(onClick = onSend, enabled = text.isNotEmpty(), modifier = Modifier.semantics { contentDescription = "发送" }, shapes = IconButtonDefaults.shapes()) {
            Icon(MouseSarIcons.ArrowUp, null)
        }
    }
    Row(modifier, verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        Surface(Modifier.weight(1f), RoundedCornerShape(24.dp), colors.surfaceContainerHighest) {
            if (compact) {
                Row(Modifier.padding(end = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    field(Modifier.weight(1f))
                    send()
                }
            } else {
                Box {
                    field(Modifier.fillMaxSize().padding(bottom = 48.dp))
                    Box(Modifier.align(Alignment.BottomEnd).padding(8.dp)) { send() }
                }
            }
        }
        if (onClose != null) {
            FilledTonalIconButton(onClick = onClose, modifier = Modifier.semantics { contentDescription = "收起键盘" }, shapes = IconButtonDefaults.shapes()) { Icon(MouseSarIcons.Down, null) }
        }
    }
}

private class KeyActions(val press: (Int) -> Unit, val release: (Int) -> Unit, val stateOf: (Int) -> ModifierState?)

@Composable
private fun KeyRows(rows: List<List<KeyCap>>, keys: KeyActions, modifier: Modifier) {
    Column(modifier, verticalArrangement = Arrangement.spacedBy(4.dp)) {
        for (row in rows) {
            Row(Modifier.weight(1f).fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                for (cap in row) KeyButton(cap, keys)
            }
        }
    }
}

@Composable
private fun RowScope.KeyButton(cap: KeyCap, keys: KeyActions) {
    var pressed by remember { mutableStateOf(false) }
    val view = LocalView.current
    val state = keys.stateOf(cap.key)
    val colors = MaterialTheme.colorScheme
    val (container, content) = when {
        state == ModifierState.Locked -> colors.primary to colors.onPrimary
        pressed || state == ModifierState.Held || state == ModifierState.OneShot ->
            colors.secondaryContainer to colors.onSecondaryContainer
        else -> colors.surfaceContainerHighest to colors.onSurface
    }
    Surface(
        color = container,
        contentColor = content,
        shape = MaterialTheme.shapes.small,
        modifier = Modifier
            .weight(cap.width)
            .fillMaxHeight()
            .pointerInput(cap.key, LocalPageShown.current) {
                // Press on finger down and release on finger up, so modifiers can be held while another finger taps a key.
                awaitEachGesture {
                    awaitFirstDown().consume()
                    pressed = true
                    view.buzz(Buzz.Key)
                    keys.press(cap.key)
                    try {
                        waitForUpOrCancellation()?.consume()
                    } finally {
                        pressed = false
                        keys.release(cap.key)
                    }
                }
            }
            .shrinkWhile(pressed),
    ) {
        Text(
            cap.label,
            fontSize = if (cap.label.length > 3) 11.sp else 14.sp,
            textAlign = TextAlign.Center,
            maxLines = 1,
            modifier = Modifier.fillMaxSize().wrapContentHeight(Alignment.CenterVertically),
        )
    }
}

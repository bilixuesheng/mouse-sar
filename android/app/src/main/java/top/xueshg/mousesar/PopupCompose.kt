package top.xueshg.mousesar

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import top.xueshg.mousesar.core.protocol.PopupMessage
import top.xueshg.mousesar.settings.AppSettings
import kotlin.math.roundToInt

private const val MAX_TITLE_LENGTH = 50
private const val MAX_CONTENT_LENGTH = 2000
private const val MIN_FONT_SIZE = 12f
private const val MAX_FONT_SIZE = 240f
private const val MAX_AUTO_CLOSE_SECONDS = 3600

/** Full-screen dialog around [PopupComposeScreen]; open it from the control page's 弹窗消息 entry. */
@Composable
fun PopupComposeDialog(onSend: (PopupMessage) -> Unit, onDismiss: () -> Unit) {
    Dialog(onDismissRequest = onDismiss, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        PopupComposeScreen(
            onSend = {
                onSend(it)
                onDismiss()
            },
            onCancel = onDismiss,
        )
    }
}

/** Writes one 弹窗消息: title, content, font size, optional auto-close seconds and full screen (all but the text remembered). */
@Composable
fun PopupComposeScreen(onSend: (PopupMessage) -> Unit, onCancel: () -> Unit, modifier: Modifier = Modifier) {
    var title by rememberSaveable { mutableStateOf("") }
    var content by rememberSaveable { mutableStateOf("") }
    val settings = AppSettings.get(LocalContext.current)
    // Apart from the setting while typing, which may be no valid number yet.
    var autoCloseText by rememberSaveable { mutableStateOf(settings.popupAutoCloseSeconds.toString()) }
    val fontSize = settings.popupFontSize
    val autoClose = settings.popupAutoClose
    val fullScreen = settings.popupFullScreen

    val autoCloseSeconds = autoCloseText.toIntOrNull()?.takeIf { it in 1..MAX_AUTO_CLOSE_SECONDS }
    val canSend = content.isNotBlank() && (!autoClose || autoCloseSeconds != null)

    Surface(modifier.fillMaxSize(), color = MaterialTheme.colorScheme.surface) {
        Column(
            Modifier.safeDrawingPadding().imePadding().verticalScroll(rememberScrollState()).padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text("弹窗消息", style = MaterialTheme.typography.headlineSmall)
            OutlinedTextField(
                value = title,
                onValueChange = { title = it.take(MAX_TITLE_LENGTH) },
                label = { Text("标题（可不填）") },
                singleLine = true,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = content,
                onValueChange = { content = it.take(MAX_CONTENT_LENGTH) },
                label = { Text("内容") },
                minLines = 3,
                modifier = Modifier.fillMaxWidth(),
            )

            Text("字号：$fontSize", style = MaterialTheme.typography.titleSmall)
            Slider(
                value = fontSize.toFloat(),
                onValueChange = { settings.popupFontSize = it.roundToInt() },
                valueRange = MIN_FONT_SIZE..MAX_FONT_SIZE,
            )

            SwitchRow("自动关闭", autoClose) { settings.popupAutoClose = it }
            if (autoClose) {
                OutlinedTextField(
                    value = autoCloseText,
                    onValueChange = { typed ->
                        autoCloseText = typed.filter(Char::isDigit).take(4)
                        autoCloseText.toIntOrNull()?.takeIf { it in 1..MAX_AUTO_CLOSE_SECONDS }?.let { settings.popupAutoCloseSeconds = it }
                    },
                    label = { Text("几秒后关闭") },
                    supportingText = { Text("1 到 $MAX_AUTO_CLOSE_SECONDS 秒") },
                    isError = autoCloseSeconds == null,
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    modifier = Modifier.fillMaxWidth(),
                )
            } else {
                Text(
                    "不自动关闭时，需要对方点“知道了”才会关闭。",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            SwitchRow("全屏显示", fullScreen) { settings.popupFullScreen = it }

            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextButton(onClick = onCancel) { Text("取消") }
                Button(
                    enabled = canSend,
                    onClick = {
                        onSend(
                            PopupMessage(
                                title = title.trim(),
                                content = content,
                                fontSize = fontSize,
                                autoCloseSeconds = if (autoClose) autoCloseSeconds else null,
                                fullScreen = fullScreen,
                            ),
                        )
                    },
                ) { Text("发送") }
            }
        }
    }
}

@Composable
private fun SwitchRow(label: String, checked: Boolean, onCheckedChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Text(label, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f))
        Switch(checked = checked, onCheckedChange = onCheckedChange)
    }
}

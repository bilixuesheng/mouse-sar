package top.xueshg.mousesar

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import kotlin.math.roundToInt
import top.xueshg.mousesar.core.protocol.PopupMessage
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.ui.SectionCard
import top.xueshg.mousesar.ui.SettingGroup
import top.xueshg.mousesar.ui.SliderRow
import top.xueshg.mousesar.ui.SubPageFrame
import top.xueshg.mousesar.ui.SwitchRow
import top.xueshg.mousesar.ui.sharedContainer

private const val MAX_TITLE_LENGTH = 50
private const val MAX_CONTENT_LENGTH = 2000
private const val MIN_FONT_SIZE = 12f
private const val MAX_FONT_SIZE = 240f
private const val MAX_AUTO_CLOSE_SECONDS = 3600

/** Ties the page to the button that opens it. */
const val POPUP_CONTAINER = "popup"

/** Writes one 弹窗消息: title, content, font size, optional auto-close seconds and full screen (all but the text remembered). */
@Composable
fun PopupComposePage(onSend: (PopupMessage) -> Unit, onBack: () -> Unit) {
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

    SubPageFrame("弹窗消息", onBack, Modifier.sharedContainer(POPUP_CONTAINER, page = true)) {
        SectionCard {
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
                minLines = 4,
                modifier = Modifier.fillMaxWidth(),
            )
        }
        SettingGroup("显示方式", note = "这些选择会记住，下次不用再调。") {
            SliderRow("字号", "$fontSize", fontSize.toFloat(), MIN_FONT_SIZE..MAX_FONT_SIZE) { settings.popupFontSize = it.roundToInt() }
            SwitchRow("自动关闭", if (autoClose) null else "不自动关闭时，对方点“知道了”才会关闭", autoClose) { settings.popupAutoClose = it }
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
                    modifier = Modifier.fillMaxWidth().background(MaterialTheme.colorScheme.surfaceContainerLow).padding(16.dp),
                )
            }
            SwitchRow("全屏显示", null, fullScreen) { settings.popupFullScreen = it }
        }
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
                onBack()
            },
            modifier = Modifier.fillMaxWidth().height(52.dp),
            shapes = ButtonDefaults.shapes(),
        ) { Text("发送") }
    }
}

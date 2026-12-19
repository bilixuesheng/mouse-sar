package top.xueshg.mousesar

import android.os.Build
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3ExpressiveApi
import androidx.compose.material3.MaterialExpressiveTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.dynamicLightColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.pointer.changedToDownIgnoreConsumed
import androidx.compose.ui.input.pointer.changedToUpIgnoreConsumed
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.launch
import top.xueshg.mousesar.core.gesture.GestureRecognizer
import top.xueshg.mousesar.core.gesture.TouchAction
import top.xueshg.mousesar.core.gesture.TouchEvent
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.PopupRejected
import java.io.IOException

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent { MouseSarTheme { MouseSarApp() } }
    }
}

@OptIn(ExperimentalMaterial3ExpressiveApi::class)
@Composable
private fun MouseSarTheme(content: @Composable () -> Unit) {
    val colorScheme = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
        dynamicLightColorScheme(LocalContext.current)
    } else {
        lightColorScheme()
    }
    MaterialExpressiveTheme(colorScheme = colorScheme, content = content)
}

@Composable
private fun MouseSarApp() {
    val scope = rememberCoroutineScope()
    var host by remember { mutableStateOf("") }
    var status by remember { mutableStateOf("") }
    var connection by remember { mutableStateOf<PcConnection?>(null) }
    var connecting by remember { mutableStateOf(false) }
    var composingPopup by remember { mutableStateOf(false) }
    val context = LocalContext.current

    fun connect() {
        connecting = true
        status = "正在连接…"
        val pending = PcConnection(
            scope,
            onMessage = { message ->
                if (message is PopupRejected) {
                    scope.launch { Toast.makeText(context, "对方已关闭弹窗", Toast.LENGTH_LONG).show() }
                }
            },
        ) {
            connection = null
            composingPopup = false
            status = "连接已断开"
        }
        scope.launch {
            try {
                pending.connect(host.trim())
                connection = pending
                status = "已连接 ${host.trim()}"
            } catch (e: IOException) {
                pending.close()
                status = "连接失败：${e.message}"
            } finally {
                connecting = false
            }
        }
    }

    Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.surface) {
        Column(
            Modifier.safeDrawingPadding().padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            val current = connection
            if (current == null) {
                OutlinedTextField(
                    value = host,
                    onValueChange = { host = it },
                    label = { Text("电脑端 IP") },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                    modifier = Modifier.fillMaxWidth(),
                )
                Button(onClick = ::connect, enabled = !connecting && host.isNotBlank()) { Text("连接") }
            } else {
                OutlinedButton(onClick = current::close) { Text("断开") }
                // Temporary entry until the control page's top-right 弹窗消息 entry exists.
                OutlinedButton(onClick = { composingPopup = true }) { Text("弹窗消息") }
                if (composingPopup) {
                    PopupComposeDialog(onSend = { current.send(listOf(it)) }, onDismiss = { composingPopup = false })
                }
            }
            if (status.isNotEmpty()) Text(status, style = MaterialTheme.typography.bodyMedium)
            if (current != null) {
                TouchArea(onMessages = current::send, modifier = Modifier.weight(1f).fillMaxWidth())
            }
        }
    }
}

/** 触控板 area: feeds raw pointer events into the 手势识别器 and forwards the resulting messages. */
@Composable
private fun TouchArea(onMessages: (List<Message>) -> Unit, modifier: Modifier) {
    val recognizer = remember { GestureRecognizer() }
    Box(
        modifier
            .clip(RoundedCornerShape(28.dp))
            .background(MaterialTheme.colorScheme.surfaceContainerHigh)
            .pointerInput(Unit) {
                awaitPointerEventScope {
                    while (true) {
                        for (change in awaitPointerEvent().changes) {
                            val action = when {
                                change.changedToDownIgnoreConsumed() -> TouchAction.Down
                                change.changedToUpIgnoreConsumed() -> TouchAction.Up
                                change.positionChanged() -> TouchAction.Move
                                else -> continue
                            }
                            val event = TouchEvent(
                                change.id.value.toInt(), action, change.position.x, change.position.y, change.uptimeMillis,
                            )
                            val messages = recognizer.onTouch(event)
                            if (messages.isNotEmpty()) onMessages(messages)
                            change.consume()
                        }
                    }
                }
            },
        contentAlignment = Alignment.Center,
    ) {
        Text("触控区", color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

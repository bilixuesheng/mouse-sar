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
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3ExpressiveApi
import androidx.compose.material3.MaterialExpressiveTheme
import androidx.compose.material3.MaterialTheme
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
import androidx.compose.runtime.saveable.rememberSaveable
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
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.core.protocol.PopupRejected
import top.xueshg.mousesar.shell.ControlMode
import top.xueshg.mousesar.shell.ControlShell
import top.xueshg.mousesar.shell.CursorMode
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

    val current = connection
    if (current != null) {
        ControlPage(current)
        return
    }
    Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.surface) {
        Column(
            Modifier.safeDrawingPadding().padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            OutlinedTextField(
                value = host,
                onValueChange = { host = it },
                label = { Text("电脑端 IP") },
                singleLine = true,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                modifier = Modifier.fillMaxWidth(),
            )
            Button(onClick = ::connect, enabled = !connecting && host.isNotBlank()) { Text("连接") }
            if (status.isNotEmpty()) Text(status, style = MaterialTheme.typography.bodyMedium)
        }
    }
}

/** 控制页: the [ControlShell] with one screen per 模式. Mode screens plug in here. */
@Composable
private fun ControlPage(connection: PcConnection) {
    var mode by rememberSaveable { mutableStateOf(ControlMode.Touchpad) }
    var cursorMode by rememberSaveable { mutableStateOf(CursorMode.Takeover) }
    ControlShell(
        mode = mode,
        onModeChange = { mode = it },
        cursorMode = cursorMode,
        onCursorModeChange = { cursorMode = it },
        onDisconnect = connection::close,
        onSendPopup = { connection.send(listOf(it)) },
    ) { current, contentPadding ->
        when (current) {
            ControlMode.Touchpad -> TouchArea(
                onMessages = connection::send,
                modifier = Modifier.fillMaxSize().padding(contentPadding).padding(horizontal = 12.dp),
            )
            ControlMode.Keyboard -> KeyboardScreen(
                onMessages = connection::send,
                modifier = Modifier.fillMaxSize().padding(contentPadding).imePadding().padding(horizontal = 12.dp),
            )
            ControlMode.Screen -> ModePlaceholder("投屏模式", contentPadding)
        }
    }
}

@Composable
private fun ModePlaceholder(title: String, contentPadding: PaddingValues) {
    Box(Modifier.fillMaxSize().padding(contentPadding), contentAlignment = Alignment.Center) {
        Text("$title 即将推出", color = MaterialTheme.colorScheme.onSurfaceVariant)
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

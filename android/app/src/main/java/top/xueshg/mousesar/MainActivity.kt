package top.xueshg.mousesar

import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.ExperimentalMaterial3ExpressiveApi
import androidx.compose.material3.MaterialExpressiveTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.dynamicLightColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import top.xueshg.mousesar.cast.CastScreen
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.overlay.rememberFloatingWindowOpener
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.core.protocol.PopupRejected
import top.xueshg.mousesar.shell.ControlMode
import top.xueshg.mousesar.shell.ControlShell
import top.xueshg.mousesar.shell.CursorMode

class MainActivity : ComponentActivity() {
    /** Set when the 悬浮窗 tile opened the app because the overlay permission is missing. */
    private var openFloatingRequested by mutableStateOf(false)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        openFloatingRequested = intent?.getBooleanExtra(EXTRA_OPEN_FLOATING, false) == true
        setContent {
            MouseSarTheme {
                val openFloating = rememberFloatingWindowOpener()
                LaunchedEffect(openFloatingRequested) {
                    if (openFloatingRequested) {
                        openFloatingRequested = false
                        openFloating()
                    }
                }
                MouseSarApp(openFloating)
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        if (intent.getBooleanExtra(EXTRA_OPEN_FLOATING, false)) openFloatingRequested = true
    }

    companion object {
        const val EXTRA_OPEN_FLOATING = "top.xueshg.mousesar.OPEN_FLOATING"
    }
}

@OptIn(ExperimentalMaterial3ExpressiveApi::class)
@Composable
internal fun MouseSarTheme(content: @Composable () -> Unit) {
    val colorScheme = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
        dynamicLightColorScheme(LocalContext.current)
    } else {
        lightColorScheme()
    }
    MaterialExpressiveTheme(colorScheme = colorScheme, content = content)
}

@Composable
private fun MouseSarApp(openFloating: () -> Unit) {
    val context = LocalContext.current
    val state by ConnectionManager.state.collectAsState()
    LaunchedEffect(Unit) {
        launch {
            ConnectionManager.incoming.collect { message ->
                if (message is PopupRejected) toast(context, "对方已关闭弹窗")
            }
        }
        ConnectionManager.notices.collect { toast(context, it) }
    }
    when (val current = state) {
        is ConnectionManager.State.Connected -> ControlPage(banner = null, openFloating)
        is ConnectionManager.State.Reconnecting -> ControlPage(banner = "与“${current.pc.name}”的连接断开了，正在重连…", openFloating)
        else -> HomeScreen()
    }
}

private suspend fun toast(context: Context, text: String) = withContext(Dispatchers.Main) {
    Toast.makeText(context, text, Toast.LENGTH_LONG).show()
}

/** 控制页: the [ControlShell] with one screen per 模式. Mode screens plug in here. */
@Composable
private fun ControlPage(banner: String?, openFloating: () -> Unit) {
    var mode by rememberSaveable { mutableStateOf(ControlMode.Touchpad) }
    val settings = AppSettings.get(LocalContext.current)
    val cursorMode = if (settings.independentCursor) CursorMode.Independent else CursorMode.Takeover
    ControlShell(
        mode = mode,
        onModeChange = { mode = it },
        cursorMode = cursorMode,
        onCursorModeChange = {
            settings.independentCursor = it == CursorMode.Independent
            ConnectionManager.send(settings.cursorMessages())
        },
        onDisconnect = ConnectionManager::disconnect,
        onSendPopup = { ConnectionManager.send(listOf(it)) },
        banner = banner,
        onOpenFloating = openFloating,
    ) { current, contentPadding ->
        when (current) {
            ControlMode.Touchpad -> TouchpadScreen(
                onMessages = ConnectionManager::send,
                modifier = Modifier.fillMaxSize().padding(contentPadding).padding(horizontal = 12.dp),
            )
            ControlMode.Keyboard -> KeyboardScreen(
                onMessages = ConnectionManager::send,
                modifier = Modifier.fillMaxSize().padding(contentPadding).imePadding().padding(horizontal = 12.dp),
            )
            ControlMode.Screen -> CastScreen(contentPadding)
        }
    }
}

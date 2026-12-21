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
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.ui.AppRoot
import top.xueshg.mousesar.ui.MouseSarTheme
import top.xueshg.mousesar.overlay.rememberFloatingWindowOpener
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.core.protocol.PopupRejected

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


@Composable
private fun MouseSarApp(openFloating: () -> Unit) {
    val context = LocalContext.current
    LaunchedEffect(Unit) {
        launch {
            ConnectionManager.incoming.collect { message ->
                if (message is PopupRejected) toast(context, "对方已关闭弹窗")
            }
        }
        ConnectionManager.notices.collect { toast(context, it) }
    }
    AppRoot(openFloating)
}

private suspend fun toast(context: Context, text: String) = withContext(Dispatchers.Main) {
    Toast.makeText(context, text, Toast.LENGTH_LONG).show()
}

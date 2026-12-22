package top.xueshg.mousesar

import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.Composable
import androidx.core.splashscreen.SplashScreen.Companion.installSplashScreen
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.ui.AppRoot
import top.xueshg.mousesar.ui.OpeningAnimation
import top.xueshg.mousesar.ui.MouseSarTheme
import top.xueshg.mousesar.overlay.rememberFloatingWindowOpener
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.core.protocol.PopupRejected

class MainActivity : ComponentActivity() {
    /** Set when the 悬浮窗 tile opened the app because the overlay permission is missing. */
    private var openFloatingRequested by mutableStateOf(false)

    override fun onCreate(savedInstanceState: Bundle?) {
        // The app draws the same picture as the splash screen and animates on from there: no fade in between.
        installSplashScreen().setOnExitAnimationListener { it.remove() }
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
                OpeningAnimation()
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

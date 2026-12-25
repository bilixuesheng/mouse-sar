package top.xueshg.mousesar

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.Composable
import androidx.core.content.IntentCompat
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
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.ui.AppRoot
import top.xueshg.mousesar.ui.OpeningAnimation
import top.xueshg.mousesar.ui.MouseSarTheme
import top.xueshg.mousesar.overlay.rememberFloatingWindowOpener
import top.xueshg.mousesar.core.protocol.PopupRejected
import top.xueshg.mousesar.transfer.Transfers
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.ui.TellSystemTheme

class MainActivity : ComponentActivity() {
    /** Set when the 悬浮窗 tile opened the app because the overlay permission is missing. */
    private var openFloatingRequested by mutableStateOf(false)

    /** Set when the 悬浮窗 handed over to the app: the page to show. */
    private var openTabRequested by mutableStateOf<AppTab?>(null)

    /** Set when another app shared something, so its progress shows. */
    private var openSendRequested by mutableStateOf(false)

    override fun onCreate(savedInstanceState: Bundle?) {
        // The app draws the same picture as the splash screen and animates on from there: no fade in between.
        installSplashScreen().setOnExitAnimationListener { it.remove() }
        Lab.off = intent.getStringExtra("off") ?: ""
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        // Restored after a rotation or by the system, the intent is an old one.
        if (savedInstanceState == null) take(intent)
        setContent {
            MouseSarTheme {
                TellSystemTheme(AppSettings.get(this))
                val openFloating = rememberFloatingWindowOpener()
                LaunchedEffect(openFloatingRequested) {
                    if (openFloatingRequested) {
                        openFloatingRequested = false
                        openFloating()
                    }
                }
                MouseSarApp(openFloating, openTabRequested, onTabOpened = { openTabRequested = null }, openSendRequested, onSendOpened = { openSendRequested = false })
                OpeningAnimation()
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        take(intent)
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) Transfers.syncClipboard(this)
    }

    /** What the app was opened for, apart from just being opened. */
    private fun take(intent: Intent) {
        if (intent.getBooleanExtra(EXTRA_OPEN_FLOATING, false)) openFloatingRequested = true
        if (intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY != 0) return // sent already, the first time
        openTabRequested = AppTab.entries.firstOrNull { it.name == intent.getStringExtra(EXTRA_TAB) }
        val uris = when (intent.action) {
            Intent.ACTION_SEND -> listOfNotNull(IntentCompat.getParcelableExtra(intent, Intent.EXTRA_STREAM, Uri::class.java))
            Intent.ACTION_SEND_MULTIPLE -> IntentCompat.getParcelableArrayListExtra(intent, Intent.EXTRA_STREAM, Uri::class.java).orEmpty()
            else -> return
        }
        Transfers.share(this, uris, intent.getCharSequenceExtra(Intent.EXTRA_TEXT)?.toString())
        if (uris.isNotEmpty()) openSendRequested = true
    }

    companion object {
        const val EXTRA_OPEN_FLOATING = "top.xueshg.mousesar.OPEN_FLOATING"

        /** The name of the [AppTab] to show. */
        const val EXTRA_TAB = "top.xueshg.mousesar.TAB"
    }
}


@Composable
private fun MouseSarApp(openFloating: () -> Unit, openTab: AppTab?, onTabOpened: () -> Unit, openSend: Boolean, onSendOpened: () -> Unit) {
    val context = LocalContext.current
    LaunchedEffect(Unit) {
        launch {
            ConnectionManager.incoming.collect { message ->
                if (message is PopupRejected) toast(context, "对方已关闭弹窗")
            }
        }
        launch { Transfers.notices.collect { toast(context, it) } }
        ConnectionManager.notices.collect { toast(context, it) }
    }
    AppRoot(openFloating, openTab, onTabOpened, openSend, onSendOpened)
}

private suspend fun toast(context: Context, text: String) = withContext(Dispatchers.Main) {
    Toast.makeText(context, text, Toast.LENGTH_LONG).show()
}

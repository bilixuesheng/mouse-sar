package top.xueshg.mousesar.connection

import android.content.Context
import android.net.wifi.WifiManager
import android.os.Build
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.compose.LifecycleStartEffect

/**
 * While this is on screen, keeps the phone's Wi-Fi radio from napping between packets. Its power saving otherwise
 * holds traffic back for up to a tenth of a second at a time, and the cursor on the PC and the picture of a 投屏 move in
 * jerks.
 */
@Composable
fun LowLatencyWifi() {
    val context = LocalContext.current.applicationContext
    val locks = remember {
        val wifi = context.getSystemService(Context.WIFI_SERVICE) as? WifiManager
        @Suppress("DEPRECATION")
        val modes = buildList {
            if (Build.VERSION.SDK_INT >= 29) add(WifiManager.WIFI_MODE_FULL_LOW_LATENCY)
            // The one above only counts while the app itself is in front, so not for the 悬浮窗. From Android 14 on this one
            // is the same.
            if (Build.VERSION.SDK_INT < 34) add(WifiManager.WIFI_MODE_FULL_HIGH_PERF)
        }
        modes.mapNotNull { wifi?.createWifiLock(it, "Mouse SAR")?.apply { setReferenceCounted(false) } }
    }
    LifecycleStartEffect(locks) {
        locks.forEach { it.acquire() }
        onStopOrDispose { locks.forEach { it.release() } }
    }
}

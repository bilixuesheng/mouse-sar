package top.xueshg.mousesar.overlay

import android.Manifest
import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext

/**
 * Returns a function that opens the 悬浮窗. The first time, it explains and sends the user to the system's
 * "显示在其他应用上层" switch, then opens the window when they come back with it on. On Android 13+ it also asks
 * to show the 悬浮窗 notification (the window works without it). Once open, the app steps aside.
 */
@Composable
fun rememberFloatingWindowOpener(): () -> Unit {
    val context = LocalContext.current
    var explaining by remember { mutableStateOf(false) }

    fun show() {
        FloatingWindowService.start(context)
        context.findActivity()?.moveTaskToBack(true)
    }

    val notifications = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { show() }
    fun startWithNotification() {
        if (Build.VERSION.SDK_INT >= 33) notifications.launch(Manifest.permission.POST_NOTIFICATIONS) else show()
    }
    val overlaySettings = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        if (FloatingWindowService.canShow(context)) startWithNotification()
    }

    if (explaining) {
        AlertDialog(
            onDismissRequest = { explaining = false },
            title = { Text("允许显示悬浮窗") },
            text = {
                Text("悬浮窗要浮在其他 App 上面，需要“显示在其他应用上层”权限。点“去授权”，在列表里打开 Mouse SAR 的开关，再返回这里。")
            },
            confirmButton = {
                TextButton(onClick = {
                    explaining = false
                    overlaySettings.launch(
                        Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:${context.packageName}")),
                    )
                }, shapes = ButtonDefaults.shapes()) { Text("去授权") }
            },
            dismissButton = { TextButton(onClick = { explaining = false }, shapes = ButtonDefaults.shapes()) { Text("取消") } },
        )
    }

    return {
        when {
            FloatingWindowService.running.value -> context.findActivity()?.moveTaskToBack(true)
            FloatingWindowService.canShow(context) -> startWithNotification()
            else -> explaining = true
        }
    }
}

private tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}

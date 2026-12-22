package top.xueshg.mousesar.settings

import android.annotation.SuppressLint
import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.PowerManager
import android.provider.Settings
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.compose.LifecycleResumeEffect
import top.xueshg.mousesar.ui.ChoiceRow
import top.xueshg.mousesar.ui.ListRow
import top.xueshg.mousesar.ui.SettingGroup
import top.xueshg.mousesar.ui.SubPageFrame
import top.xueshg.mousesar.ui.SwitchRow

/** 连接与后台: connecting on its own, and what keeps the connection alive while the app is not on screen. */
@Composable
fun ConnectionSettings(onBack: () -> Unit) = SubPageFrame("连接与后台", onBack) {
    val context = LocalContext.current
    val settings = AppSettings.get(context)
    SettingGroup("连接") {
        SwitchRow("自动连接", "打开 App 时连上附近已配对的电脑", settings.autoConnect) { settings.autoConnect = it }
        ChoiceRow("连接后先打开", null, START_TABS.map { it.name to it.label }, settings.startTab) { settings.startTab = it }
    }
    SettingGroup("后台") {
        SwitchRow("后台保持连接", "切到别的 App 也不断开；连接期间通知栏会有一条通知", settings.keepAlive) { settings.keepAlive = it }
        if (settings.keepAlive) {
            ChoiceRow(
                "锁屏后保持", "时间越长越费电；断开后亮屏会马上重连",
                listOf(0 to "不保持", 10 to "10 分钟", 60 to "1 小时", AppSettings.ALWAYS to "一直"), settings.lockedMinutes,
            ) { settings.lockedMinutes = it }
        }
    }
    var unrestricted by remember { mutableStateOf(isUnrestricted(context)) }
    LifecycleResumeEffect(Unit) {
        unrestricted = isUnrestricted(context)
        onPauseOrDispose {}
    }
    SettingGroup("系统限制", note = "小米、华为、荣耀、OPPO、vivo 等手机还有自己的后台管理：在应用详情里把“省电策略”设为无限制，并允许自启动。") {
        ListRow(
            "电池优化",
            if (unrestricted) "已允许 Mouse SAR 在后台运行" else "系统可能在后台断开连接，点按允许",
            enabled = !unrestricted,
            onClick = { askForUnrestricted(context) },
        )
        ListRow("应用详情", "自启动、省电策略和通知权限", onClick = {
            context.startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:${context.packageName}")))
        })
    }
}

private fun isUnrestricted(context: Context) = runCatching {
    context.getSystemService(PowerManager::class.java)?.isIgnoringBatteryOptimizations(context.packageName) == true
}.getOrDefault(false)

/** The system's own yes/no question; some phones leave it out and only have the list. */
@SuppressLint("BatteryLife") // installed from GitHub, not Google Play; and it is what the app needs it for
private fun askForUnrestricted(context: Context) {
    try {
        context.startActivity(Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:${context.packageName}")))
    } catch (_: ActivityNotFoundException) {
        runCatching { context.startActivity(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)) }
    }
}

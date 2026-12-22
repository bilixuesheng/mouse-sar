package top.xueshg.mousesar.connection

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import android.util.Log
import androidx.compose.runtime.snapshotFlow
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch
import top.xueshg.mousesar.MainActivity
import top.xueshg.mousesar.R
import top.xueshg.mousesar.overlay.FloatingWindowService
import top.xueshg.mousesar.settings.AppSettings

/**
 * 后台保持连接: a foreground service that runs as long as there is a connection (or one is being restored), so the
 * system does not freeze or kill the app in the background. With the screen off it keeps the processor awake for as
 * long as 锁屏后保持 says; after that the connection may drop, and it is restored at once when the screen comes on.
 * If the system kills the app anyway, the service is started again and reconnects.
 */
class ConnectionService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val settings by lazy { AppSettings.get(this) }
    private var following = false
    private val awake by lazy {
        getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "MouseSar:connection").apply { setReferenceCounted(false) }
    }

    private val screen = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            if (intent.action == Intent.ACTION_SCREEN_OFF) {
                when (val minutes = settings.lockedMinutes) {
                    0 -> Unit
                    AppSettings.ALWAYS -> @Suppress("WakelockTimeout") awake.acquire()
                    else -> awake.acquire(minutes * 60_000L)
                }
            } else {
                release()
                ConnectionManager.retryNow(this@ConnectionService)
            }
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        registerReceiver(screen, IntentFilter(Intent.ACTION_SCREEN_OFF).apply { addAction(Intent.ACTION_SCREEN_ON) })
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        try {
            show(notification("正在连接…"))
        } catch (e: IllegalStateException) {
            // Started again by the system at a moment when it does not let apps have a foreground service.
            Log.w("MouseSar", "No foreground service now", e)
            stopSelf()
            return START_NOT_STICKY
        }
        if (intent?.action == ACTION_DISCONNECT) ConnectionManager.disconnect()
        // Without an intent the system started it again after killing the app: pick up where it was.
        if (intent == null) PairedPcs.get(this).find(settings.heldPc)?.let { ConnectionManager.resume(this, it) }
        follow()
        return START_STICKY
    }

    private fun follow() {
        if (following) return
        following = true
        scope.launch {
            combine(ConnectionManager.state, snapshotFlow { settings.keepAlive }) { state, wanted -> state.takeIf { wanted } }.collect { state ->
                when (state) {
                    is ConnectionManager.State.Connected -> {
                        settings.heldPc = state.pc.fingerprint
                        show(notification("已连接“${state.pc.name}”"))
                    }
                    is ConnectionManager.State.Reconnecting -> show(notification("与“${state.pc.name}”的连接断开了，正在重连…"))
                    is ConnectionManager.State.Connecting -> Unit
                    ConnectionManager.State.Idle, null -> {
                        settings.heldPc = ""
                        stopSelf()
                    }
                }
            }
        }
    }

    override fun onDestroy() {
        scope.cancel()
        release()
        unregisterReceiver(screen)
        super.onDestroy()
    }

    private fun release() {
        if (awake.isHeld) awake.release()
    }

    private fun show(notification: Notification) {
        val type = if (Build.VERSION.SDK_INT >= 29) ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE else 0
        ServiceCompat.startForeground(this, NOTIFICATION_ID, notification, type)
    }

    private fun notification(text: String): Notification {
        getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(CHANNEL, "连接状态", NotificationManager.IMPORTANCE_LOW).apply { description = "连着电脑时常驻，让系统不在后台断开连接" },
        )
        val flags = PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        val builder = NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_cursor)
            .setContentTitle(text)
            .setContentText("点按回到 Mouse SAR")
            .setContentIntent(PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), flags))
            .setOngoing(true)
            .setSilent(true)
            .setShowWhen(false)
        if (FloatingWindowService.canShow(this)) {
            builder.addAction(0, "悬浮窗", PendingIntent.getForegroundService(this, 2, Intent(this, FloatingWindowService::class.java), flags))
        }
        builder.addAction(
            0, "断开", PendingIntent.getService(this, 3, Intent(this, ConnectionService::class.java).setAction(ACTION_DISCONNECT), flags),
        )
        return builder.build()
    }

    companion object {
        private const val CHANNEL = "connection"
        private const val NOTIFICATION_ID = 2
        private const val ACTION_DISCONNECT = "top.xueshg.mousesar.DISCONNECT"

        /** Holds the current connection from now on; the service ends by itself when there is none. */
        fun start(context: Context) {
            try {
                context.startForegroundService(Intent(context, ConnectionService::class.java))
            } catch (e: IllegalStateException) {
                // Not allowed while the app is in the background; it is started again when the user comes back.
                Log.w("MouseSar", "No foreground service now", e)
            }
        }
    }
}

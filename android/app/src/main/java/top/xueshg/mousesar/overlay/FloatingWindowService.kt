package top.xueshg.mousesar.overlay

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.graphics.PixelFormat
import android.os.Build
import android.os.IBinder
import android.provider.Settings
import android.view.Choreographer
import android.view.Gravity
import android.view.WindowManager
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.platform.ComposeView
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import androidx.lifecycle.setViewTreeLifecycleOwner
import androidx.savedstate.SavedStateRegistry
import androidx.savedstate.SavedStateRegistryController
import androidx.savedstate.SavedStateRegistryOwner
import androidx.savedstate.setViewTreeSavedStateRegistryOwner
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import top.xueshg.mousesar.MainActivity
import top.xueshg.mousesar.ui.MouseSarTheme
import top.xueshg.mousesar.R
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.shell.AppTab

/**
 * 悬浮窗服务: a foreground service that shows the 悬浮窗 over other apps (TYPE_APPLICATION_OVERLAY) and keeps the
 * process, and so the control connection, alive while the user is in another app.
 */
class FloatingWindowService : Service(), LifecycleOwner, SavedStateRegistryOwner {
    private val lifecycleRegistry = LifecycleRegistry(this)
    private val savedState = SavedStateRegistryController.create(this)
    override val lifecycle: Lifecycle get() = lifecycleRegistry
    override val savedStateRegistry: SavedStateRegistry get() = savedState.savedStateRegistry

    private lateinit var windowManager: WindowManager
    private lateinit var view: ComposeView
    private lateinit var params: WindowManager.LayoutParams
    private val rect = mutableStateOf(WindowRect(0, 0, 0, 0))

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        savedState.performRestore(null)
        lifecycleRegistry.currentState = Lifecycle.State.CREATED
        startInForeground()

        windowManager = getSystemService(WindowManager::class.java)
        val settings = AppSettings.get(this)
        params = WindowManager.LayoutParams(
            0, 0,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
            PixelFormat.TRANSLUCENT,
        ).apply {
            gravity = Gravity.TOP or Gravity.START
            alpha = settings.floatingAlpha
            softInputMode = WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE
        }
        view = ComposeView(this).apply {
            setViewTreeLifecycleOwner(this@FloatingWindowService)
            setViewTreeSavedStateRegistryOwner(this@FloatingWindowService)
            setContent {
                MouseSarTheme {
                    FloatingWindow(
                        rect = { rect.value },
                        screen = ::screenSize,
                        onRect = ::applyRect,
                        onFocusable = ::setFocusable,
                        onAlpha = { params.alpha = it; windowManager.updateViewLayout(view, params) },
                        onClose = { stop(this@FloatingWindowService) },
                        onBackToApp = ::backToApp,
                    )
                }
            }
        }
        windowManager.addView(view, params)
        lifecycleRegistry.currentState = Lifecycle.State.RESUMED
        _running.value = true
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) stopSelf()
        return START_NOT_STICKY
    }

    override fun onDestroy() {
        _running.value = false
        lifecycleRegistry.currentState = Lifecycle.State.DESTROYED
        if (::view.isInitialized) runCatching { windowManager.removeView(view) }
        super.onDestroy()
    }

    /** Shows the app, on the page that does what the window did, in place of the window. */
    private fun backToApp() {
        val tab = if (AppSettings.get(this).floatingKeyboard) AppTab.Keyboard else AppTab.Touchpad
        startActivity(
            Intent(this, MainActivity::class.java).putExtra(MainActivity.EXTRA_TAB, tab.name).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
        )
        stop(this)
    }

    /** Screen size in pixels, for the window maths. */
    private fun screenSize(): Pair<Int, Int> {
        val metrics = resources.displayMetrics
        return metrics.widthPixels to metrics.heightPixels
    }

    /**
     * Moves or resizes the window. Touch moves arrive faster than the screen refreshes, and each window update is a
     * round trip to the system plus a relayout: the new place is kept at once (later moves build on it) but sent to
     * the window manager at most once per frame.
     */
    private fun applyRect(new: WindowRect) {
        rect.value = new
        params.x = new.x
        params.y = new.y
        params.width = new.width
        params.height = new.height
        if (layoutPending) return
        layoutPending = true
        Choreographer.getInstance().postFrameCallback(applyLayout)
    }

    private var layoutPending = false
    private val applyLayout = Choreographer.FrameCallback {
        layoutPending = false
        if (view.isAttachedToWindow) windowManager.updateViewLayout(view, params)
    }

    /** The window takes key focus only in 键盘模式, so the input method can type into it. */
    private fun setFocusable(focusable: Boolean) {
        val flag = WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
        val flags = if (focusable) params.flags and flag.inv() else params.flags or flag
        if (flags == params.flags) return
        params.flags = flags
        if (view.isAttachedToWindow) windowManager.updateViewLayout(view, params)
    }

    private fun startInForeground() {
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(
            NotificationChannel(CHANNEL, "悬浮窗", NotificationManager.IMPORTANCE_LOW).apply {
                description = "悬浮窗打开时常驻，用来快速关闭它"
            },
        )
        val open = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val close = PendingIntent.getService(
            this, 1, Intent(this, FloatingWindowService::class.java).setAction(ACTION_STOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val notification: Notification = NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_floating)
            .setContentTitle("Mouse SAR 悬浮窗已打开")
            .setContentText("在任何 App 里都能控制电脑")
            .setContentIntent(open)
            .addAction(0, "关闭悬浮窗", close)
            .setOngoing(true)
            .build()
        val type = if (Build.VERSION.SDK_INT >= 34) ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE else 0
        ServiceCompat.startForeground(this, NOTIFICATION_ID, notification, type)
    }

    companion object {
        private const val CHANNEL = "floating"
        private const val NOTIFICATION_ID = 1
        private const val ACTION_STOP = "top.xueshg.mousesar.STOP_FLOATING"

        private val _running = MutableStateFlow(false)

        /** Whether the 悬浮窗 is showing. */
        val running: StateFlow<Boolean> = _running.asStateFlow()

        fun canShow(context: Context): Boolean = Settings.canDrawOverlays(context)

        /** Shows the 悬浮窗; the caller must have checked [canShow]. */
        fun start(context: Context) {
            context.startForegroundService(Intent(context, FloatingWindowService::class.java))
        }

        fun stop(context: Context) {
            context.stopService(Intent(context, FloatingWindowService::class.java))
        }
    }
}

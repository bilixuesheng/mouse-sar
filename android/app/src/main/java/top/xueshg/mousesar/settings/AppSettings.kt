package top.xueshg.mousesar.settings

import android.content.Context
import android.content.SharedPreferences
import androidx.compose.runtime.mutableStateOf
import top.xueshg.mousesar.core.protocol.CursorAppearance
import top.xueshg.mousesar.core.protocol.CursorLabel
import top.xueshg.mousesar.core.protocol.CursorMode
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.SetCursorMode
import kotlin.properties.ReadWriteProperty
import kotlin.reflect.KProperty

/**
 * 手机端 settings: persisted in SharedPreferences and observable from Compose (reading a property inside a
 * composable recomposes it when the value changes). One instance per process, shared by the Activity and the
 * 悬浮窗 service: use [AppSettings.get].
 */
class AppSettings private constructor(prefs: SharedPreferences) {
    /** 光标灵敏度 in 接管光标 (the system cursor; Windows adds its own pointer acceleration on top). */
    var sensitivityTakeover by prefs.float("sensitivity", 1f)

    /** 光标灵敏度 in 独立光标 (desktop pixels, with Mouse SAR's own acceleration). */
    var sensitivityIndependent by prefs.float("sensitivity_independent", 1.4f)

    /** 设备名称 the user chose for this phone; blank means the system's device name. */
    var deviceName by prefs.string("device_name", "")

    /** 自然滚动: the content follows the fingers. */
    var naturalScroll by prefs.boolean("natural_scroll", true)

    /** 双击按住拖动: tap, touch again and slide drags. A single click then waits a moment for the second touch. */
    var tapDrag by prefs.boolean("tap_drag", true)

    /** 滚动速度: how far the content moves per finger travel. */
    var scrollSpeed by prefs.float("scroll_speed", 1f)

    /** 振动反馈: a short vibration on clicks, keys and switches. */
    var haptics by prefs.boolean("haptics", true)

    /** 控制时屏幕常亮: the phone stays on while a 模式 page is showing and connected. */
    var keepScreenOn by prefs.boolean("keep_screen_on", true)

    // 外观.
    var themeMode by prefs.int("theme_mode", THEME_SYSTEM)
    var dynamicColor by prefs.boolean("dynamic_color", true)
    var liquidGlass by prefs.boolean("liquid_glass", true)
    var openingAnimation by prefs.boolean("opening_animation", true)

    // 连接与后台.
    /** 自动连接: once per app start, to a 已配对 电脑端 that is on the network. */
    var autoConnect by prefs.boolean("auto_connect", true)

    /** The page (an AppTab's name) a new connection opens. */
    var startTab by prefs.string("start_tab", "Touchpad")

    /** 后台保持连接: a foreground service keeps the app, and so the connection, alive. */
    var keepAlive by prefs.boolean("keep_alive", true)

    /** How long the connection is kept up with the screen off, in minutes: 0 not at all, [ALWAYS] without end. */
    var lockedMinutes by prefs.int("locked_minutes", 10)

    /** The 电脑端 (fingerprint) the background service holds on to, for when the system restarts it; blank for none. */
    var heldPc by prefs.string("held_pc", "")
    var askedForNotifications by prefs.boolean("asked_for_notifications", false)

    /** 浏览磁盘: how a folder is sorted (a PcOrder's name). */
    var browseOrder by prefs.string("browse_order", "Name")

    /** 光标模式: true for 独立光标, false for 接管光标. Each 手机端 chooses its own. */
    var independentCursor by prefs.boolean("independent_cursor", false)

    // 独立光标 look (0xRRGGBB colours). The fill is always black and has no setting.
    var cursorEdgeRgb by prefs.int("cursor_edge", CursorAppearance.Default.edgeRgb)
    var cursorGlowRgb by prefs.int("cursor_glow", CursorAppearance.Default.glowRgb)
    var cursorGlowStrength by prefs.int("cursor_glow_strength", CursorAppearance.Default.glowStrength)
    var cursorShowLabel by prefs.boolean("cursor_label", CursorAppearance.Default.showLabel)

    /** 光标大小 in percent of the normal size. */
    var cursorSizePercent by prefs.int("cursor_size", CursorAppearance.Default.sizePercent)

    /** The name label's size in percent, of the cursor's own size or else ([cursorLabelFollows] off) of the normal one. */
    var cursorLabelPercent by prefs.int("cursor_label_size", 100)
    var cursorLabelFollows by prefs.boolean("cursor_label_follows", true)
    var cursorLabelRgb by prefs.int("cursor_label_fill", CursorLabel.DEFAULT_FILL)

    /** The name label's look, as the 电脑端 is told it. */
    val cursorLabel: CursorLabel
        get() = CursorLabel(if (cursorLabelFollows) cursorSizePercent * cursorLabelPercent / 100 else cursorLabelPercent, cursorLabelRgb)

    /** The 独立光标 look, as the 电脑端 is told it. */
    val cursorAppearance: CursorAppearance
        get() = CursorAppearance(cursorEdgeRgb, cursorGlowRgb, cursorGlowStrength, cursorShowLabel, cursorSizePercent)

    /** What to tell the 电脑端 about this phone's cursor, on every connection and after every change. */
    fun cursorMessages(): List<Message> = listOf(
        cursorAppearance,
        cursorLabel,
        SetCursorMode(if (independentCursor) CursorMode.Independent else CursorMode.Takeover),
    )

    // 悬浮窗: remembered between uses and app restarts. Position and size are window pixels; -1 means not set yet.
    var floatingX by prefs.int("floating_x", -1)
    var floatingY by prefs.int("floating_y", -1)
    var floatingWidth by prefs.int("floating_width", -1)
    var floatingHeight by prefs.int("floating_height", -1)
    var floatingAlpha by prefs.float("floating_alpha", 0.92f)
    var floatingCollapsed by prefs.boolean("floating_collapsed", false)
    /** Diameter of the collapsed ball, in dp. */
    var floatingBallSize by prefs.int("floating_ball_size", 56)
    var floatingBallX by prefs.int("floating_ball_x", -1)
    var floatingBallY by prefs.int("floating_ball_y", -1)

    // 投屏: the display (-1 = the primary one), resolution limit (0 = 原始) and bitrate (0 = 自动) last chosen.
    var castDisplayId by prefs.int("cast_display", -1)
    var castMaxHeight by prefs.int("cast_max_height", 0)
    var castBitrateKbps by prefs.int("cast_bitrate", 0)

    var castFps by prefs.int("cast_fps", 60)

    /** 单独控制窗口: whether the bar over the picture is open; closed, a small button is left of it. */
    var castWindowBar by prefs.boolean("cast_window_bar", true)

    /** What a finger on the picture did last: a CastInput's name. */
    var castInput by prefs.string("cast_input", "Touchpad")

    /** 兼容方式: the 电脑端 leaves its graphics driver out of it. */
    var castCompatible by prefs.boolean("cast_compatible", false)

    /** 投屏 shows how fast it is on the picture. */
    var castReadout by prefs.boolean("cast_readout", false)

    /** 剪贴板自动同步 with the connected 电脑端. */
    var clipboardSync by prefs.boolean("clipboard_sync", false)

    // 弹窗消息: how the last one was shown, for the next one to start from.
    var popupFontSize by prefs.int("popup_font_size", 32)
    var popupAutoClose by prefs.boolean("popup_auto_close", false)
    var popupAutoCloseSeconds by prefs.int("popup_auto_close_seconds", 10)
    var popupFullScreen by prefs.boolean("popup_full_screen", false)

    /** 悬浮窗 mode: true for 键盘模式, false for 触控板模式. */
    var floatingKeyboard by prefs.boolean("floating_keyboard", false)

    /** Forgets where the 悬浮窗 and its ball were and how big: they open as the first time. */
    fun resetFloatingPlace() {
        floatingX = -1; floatingY = -1; floatingWidth = -1; floatingHeight = -1
        floatingBallX = -1; floatingBallY = -1
        floatingCollapsed = false
    }

    companion object {
        const val MIN_SENSITIVITY = 0.3f
        const val MAX_SENSITIVITY = 3f
        const val MIN_FLOATING_ALPHA = 0.3f
        const val MIN_SCROLL_SPEED = 0.3f
        const val MAX_SCROLL_SPEED = 3f
        const val MIN_BALL_SIZE = 40
        const val MAX_BALL_SIZE = 88
        const val THEME_SYSTEM = 0
        const val THEME_LIGHT = 1
        const val THEME_DARK = 2
        const val ALWAYS = -1

        @Volatile
        private var instance: AppSettings? = null

        fun get(context: Context): AppSettings = instance ?: synchronized(this) {
            instance ?: AppSettings(
                context.applicationContext.getSharedPreferences("settings", Context.MODE_PRIVATE),
            ).also { instance = it }
        }
    }
}

/** A SharedPreferences value mirrored in Compose state; writes go to both. */
internal class Pref<T>(
    private val prefs: SharedPreferences,
    private val key: String,
    default: T,
    read: SharedPreferences.(String, T) -> T,
    private val write: SharedPreferences.Editor.(String, T) -> Unit,
) : ReadWriteProperty<Any?, T> {
    private val state = mutableStateOf(prefs.read(key, default))

    override fun getValue(thisRef: Any?, property: KProperty<*>): T = state.value

    override fun setValue(thisRef: Any?, property: KProperty<*>, value: T) {
        state.value = value
        prefs.edit().apply { write(key, value) }.apply()
    }
}

internal fun SharedPreferences.float(key: String, default: Float) =
    Pref(this, key, default, { k, d -> getFloat(k, d) }, { k, v -> putFloat(k, v) })

internal fun SharedPreferences.boolean(key: String, default: Boolean) =
    Pref(this, key, default, { k, d -> getBoolean(k, d) }, { k, v -> putBoolean(k, v) })

internal fun SharedPreferences.int(key: String, default: Int) =
    Pref(this, key, default, { k, d -> getInt(k, d) }, { k, v -> putInt(k, v) })

internal fun SharedPreferences.string(key: String, default: String) =
    Pref(this, key, default, { k, d -> getString(k, d) ?: d }, { k, v -> putString(k, v) })

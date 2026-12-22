package top.xueshg.mousesar.settings

import android.content.Context
import android.content.SharedPreferences
import androidx.compose.runtime.mutableStateOf
import top.xueshg.mousesar.core.protocol.CursorAppearance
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

    /** 光标模式: true for 独立光标, false for 接管光标. Each 手机端 chooses its own. */
    var independentCursor by prefs.boolean("independent_cursor", false)

    // 独立光标 look (0xRRGGBB colours). The fill is always black and has no setting.
    var cursorEdgeRgb by prefs.int("cursor_edge", CursorAppearance.Default.edgeRgb)
    var cursorGlowRgb by prefs.int("cursor_glow", CursorAppearance.Default.glowRgb)
    var cursorGlowStrength by prefs.int("cursor_glow_strength", CursorAppearance.Default.glowStrength)
    var cursorShowLabel by prefs.boolean("cursor_label", CursorAppearance.Default.showLabel)

    /** 光标大小 in percent of the normal size. */
    var cursorSizePercent by prefs.int("cursor_size", CursorAppearance.Default.sizePercent)

    /** The 独立光标 look, as the 电脑端 is told it. */
    val cursorAppearance: CursorAppearance
        get() = CursorAppearance(cursorEdgeRgb, cursorGlowRgb, cursorGlowStrength, cursorShowLabel, cursorSizePercent)

    /** What to tell the 电脑端 about this phone's cursor, on every connection and after every change. */
    fun cursorMessages(): List<Message> = listOf(
        cursorAppearance,
        SetCursorMode(if (independentCursor) CursorMode.Independent else CursorMode.Takeover),
    )

    // 悬浮窗: remembered between uses and app restarts. Position and size are window pixels; -1 means not set yet.
    var floatingX by prefs.int("floating_x", -1)
    var floatingY by prefs.int("floating_y", -1)
    var floatingWidth by prefs.int("floating_width", -1)
    var floatingHeight by prefs.int("floating_height", -1)
    var floatingAlpha by prefs.float("floating_alpha", 0.92f)
    var floatingCollapsed by prefs.boolean("floating_collapsed", false)
    var floatingBallX by prefs.int("floating_ball_x", -1)
    var floatingBallY by prefs.int("floating_ball_y", -1)

    // 投屏: the display (-1 = the primary one), resolution limit (0 = 原始) and bitrate (0 = 自动) last chosen.
    var castDisplayId by prefs.int("cast_display", -1)
    var castMaxHeight by prefs.int("cast_max_height", 0)
    var castBitrateKbps by prefs.int("cast_bitrate", 0)

    /** 兼容方式: the 电脑端 leaves its graphics driver out of it. */
    var castCompatible by prefs.boolean("cast_compatible", false)

    // 弹窗消息: how the last one was shown, for the next one to start from.
    var popupFontSize by prefs.int("popup_font_size", 32)
    var popupAutoClose by prefs.boolean("popup_auto_close", false)
    var popupAutoCloseSeconds by prefs.int("popup_auto_close_seconds", 10)
    var popupFullScreen by prefs.boolean("popup_full_screen", false)

    /** 悬浮窗 mode: true for 键盘模式, false for 触控板模式. */
    var floatingKeyboard by prefs.boolean("floating_keyboard", false)

    companion object {
        const val MIN_SENSITIVITY = 0.3f
        const val MAX_SENSITIVITY = 3f
        const val MIN_FLOATING_ALPHA = 0.3f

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

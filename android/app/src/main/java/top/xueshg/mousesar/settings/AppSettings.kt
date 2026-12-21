package top.xueshg.mousesar.settings

import android.content.Context
import android.content.SharedPreferences
import androidx.compose.runtime.mutableStateOf
import kotlin.properties.ReadWriteProperty
import kotlin.reflect.KProperty

/**
 * 手机端 settings: persisted in SharedPreferences and observable from Compose (reading a property inside a
 * composable recomposes it when the value changes). One instance per process, shared by the Activity and the
 * 悬浮窗 service: use [AppSettings.get].
 */
class AppSettings private constructor(prefs: SharedPreferences) {
    /** 光标灵敏度: cursor travel per finger travel on the 触控板. */
    var sensitivity by prefs.float("sensitivity", 1f)

    /** 自然滚动: the content follows the fingers. */
    var naturalScroll by prefs.boolean("natural_scroll", true)

    companion object {
        const val MIN_SENSITIVITY = 0.3f
        const val MAX_SENSITIVITY = 3f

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

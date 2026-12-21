package top.xueshg.mousesar.connection

import android.content.Context
import android.content.SharedPreferences
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/** A 电脑端 this 手机端 has paired with, and where it was last reached. */
data class PairedPc(val fingerprint: String, val name: String, val host: String, val port: Int, val lastUsedMillis: Long = 0)

/** The 已配对 电脑端 list, kept in SharedPreferences. Most recently used first. */
class PairedPcs private constructor(private val prefs: SharedPreferences) {
    private val _all = MutableStateFlow(load())
    val all: StateFlow<List<PairedPc>> = _all.asStateFlow()

    fun find(fingerprint: String): PairedPc? = _all.value.firstOrNull { it.fingerprint == fingerprint }

    @Synchronized
    fun save(pc: PairedPc) = store(listOf(pc) + _all.value.filter { it.fingerprint != pc.fingerprint })

    @Synchronized
    fun remove(fingerprint: String) = store(_all.value.filter { it.fingerprint != fingerprint })

    private fun store(list: List<PairedPc>) {
        val sorted = list.sortedByDescending { it.lastUsedMillis }
        _all.value = sorted
        val json = JSONArray(sorted.map {
            JSONObject().put("fingerprint", it.fingerprint).put("name", it.name).put("host", it.host)
                .put("port", it.port).put("lastUsed", it.lastUsedMillis)
        })
        prefs.edit().putString(KEY, json.toString()).apply()
    }

    private fun load(): List<PairedPc> = try {
        val json = JSONArray(prefs.getString(KEY, "[]"))
        List(json.length()) { i ->
            json.getJSONObject(i).let {
                PairedPc(it.getString("fingerprint"), it.getString("name"), it.getString("host"), it.getInt("port"), it.optLong("lastUsed"))
            }
        }
    } catch (e: JSONException) {
        emptyList()
    }

    companion object {
        private const val KEY = "paired_pcs"

        @Volatile
        private var instance: PairedPcs? = null

        fun get(context: Context): PairedPcs = instance ?: synchronized(this) {
            instance ?: PairedPcs(context.applicationContext.getSharedPreferences("connection", Context.MODE_PRIVATE))
                .also { instance = it }
        }
    }
}

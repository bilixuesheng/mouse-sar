package top.xueshg.mousesar.update

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.Settings
import android.text.format.Formatter
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.FileProvider
import androidx.core.content.edit
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import top.xueshg.mousesar.core.update.AppVersion
import top.xueshg.mousesar.core.update.Release
import top.xueshg.mousesar.core.update.Updater
import java.io.File

/** 应用内更新. A download goes on, and can be seen again, when the user leaves the page it was started on. */
object AppUpdate {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)

    var available by mutableStateOf<Release?>(null)
        private set
    var downloaded by mutableStateOf<File?>(null)
        private set
    var busy by mutableStateOf(false)
        private set
    var downloading by mutableStateOf(false)
        private set

    /** How much of the download is there, from 0 to 1; null while that is not known. */
    var part by mutableStateOf<Float?>(null)
        private set

    /** null: nothing has happened yet. */
    var status by mutableStateOf<String?>(null)

    private fun updater(context: Context) = Updater(HttpUpdateTransport(), loadMirrors(context))

    fun check(context: Context, quiet: Boolean) = work {
        val current = currentVersion(context)
        if (!quiet) status = "正在检查更新…"
        try {
            val release = withContext(Dispatchers.IO) { updater(context).checkForUpdate(current) }
            if (release?.version != available?.version || downloaded?.exists() == false) downloaded = null
            available = release
            when {
                downloaded != null -> Unit
                release != null -> status = "发现新版本 ${release.version}（当前 $current）"
                !quiet -> status = "已是最新版本（$current）"
            }
        } catch (e: Exception) {
            if (!quiet) status = "检查更新失败：${e.message}"
        }
    }

    fun download(context: Context, release: Release) = work {
        status = "正在给 GitHub 和镜像测速…"
        part = null
        downloading = true
        try {
            val asset = Updater.apkAssetName(release.version)
            val apk = File(File(context.cacheDir, "updates").apply { mkdirs() }, asset)
            val source = withContext(Dispatchers.IO) {
                updater(context).download(release, asset, apk) { done, size ->
                    part = if (size > 0) (done.toFloat() / size).coerceIn(0f, 1f) else null
                    status = "正在下载 ${release.version}：" + listOfNotNull(done, size.takeIf { it > 0 })
                        .joinToString(" / ") { Formatter.formatShortFileSize(context, it) }
                }
            }
            downloaded = apk
            status = "下载完成，SHA256 校验通过（来自 ${Uri.parse(source).host}）"
            install(context, apk)
        } catch (e: Exception) {
            status = "更新失败：${e.message}"
        } finally {
            downloading = false
        }
    }

    /** One thing at a time. */
    private fun work(action: suspend () -> Unit) {
        if (busy) return
        busy = true
        scope.launch { try { action() } finally { busy = false } }
    }

    /** Opens the system installer, or first the setting that lets Mouse SAR do so (安装未知应用). */
    fun install(context: Context, apk: File) {
        if (!context.packageManager.canRequestPackageInstalls()) {
            context.startActivity(
                Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${context.packageName}"))
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
            )
            status = "请允许 Mouse SAR 安装未知应用，然后点“安装”"
            return
        }
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.updates", apk)
        context.startActivity(
            Intent(Intent.ACTION_VIEW)
                .setDataAndType(uri, "application/vnd.android.package-archive")
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK),
        )
    }
}

private const val PREFS = "mousesar"
private const val MIRRORS_KEY = "update_mirrors"

/** User's 更新镜像 list; null = built-in. */
internal fun loadMirrors(context: Context): List<String>? =
    context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(MIRRORS_KEY, null)?.lines()

internal fun saveMirrors(context: Context, mirrors: List<String>?) =
    context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit {
        if (mirrors == null) remove(MIRRORS_KEY) else putString(MIRRORS_KEY, mirrors.joinToString("\n"))
    }

internal fun currentVersion(context: Context): AppVersion =
    runCatching { AppVersion.parse(context.packageManager.getPackageInfo(context.packageName, 0).versionName!!) }
        .getOrDefault(AppVersion(0, 0, 0))

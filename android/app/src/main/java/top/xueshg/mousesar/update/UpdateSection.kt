package top.xueshg.mousesar.update

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.Settings
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.FileProvider
import androidx.core.content.edit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import top.xueshg.mousesar.core.update.AppVersion
import top.xueshg.mousesar.core.update.Release
import top.xueshg.mousesar.core.update.Updater
import java.io.File
import top.xueshg.mousesar.ui.ListRow

/** 应用内更新, rows of a SettingGroup: checks on open, 下载并安装 the APK from the fastest source, 镜像 editor. */
@Composable
fun UpdateSection() {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val current = remember { currentVersion(context) }
    var available by remember { mutableStateOf<Release?>(null) }
    var downloaded by remember { mutableStateOf<File?>(null) }
    var busy by remember { mutableStateOf(false) }
    var status by remember { mutableStateOf("当前版本 $current") }
    var editingMirrors by remember { mutableStateOf(false) }

    fun updater() = Updater(HttpUpdateTransport(), loadMirrors(context))

    fun check(quiet: Boolean) {
        busy = true
        if (!quiet) status = "正在检查更新…"
        scope.launch {
            try {
                available = withContext(Dispatchers.IO) { updater().checkForUpdate(current) }
                available?.let { status = "发现新版本 ${it.version}（当前 $current）" }
                    ?: run { if (!quiet) status = "已是最新版本（$current）" }
            } catch (e: Exception) {
                if (!quiet) status = "检查更新失败：${e.message}"
            } finally {
                busy = false
            }
        }
    }

    fun downloadAndInstall(release: Release) {
        busy = true
        status = "正在给 GitHub 和镜像测速并下载…"
        scope.launch {
            try {
                val asset = Updater.apkAssetName(release.version)
                val apk = File(File(context.cacheDir, "updates").apply { mkdirs() }, asset)
                val source = withContext(Dispatchers.IO) { updater().download(release, asset, apk) }
                downloaded = apk
                status = "下载完成，SHA256 校验通过（来自 ${Uri.parse(source).host}）"
                install(context, apk)?.let { status = it }
            } catch (e: Exception) {
                status = "更新失败：${e.message}"
            } finally {
                busy = false
            }
        }
    }

    LaunchedEffect(Unit) { check(quiet = true) }

    val release = available
    val apk = downloaded
    ListRow("Mouse SAR", status) {
        when {
            apk != null -> FilledTonalButton(onClick = { install(context, apk)?.let { status = it } }, shapes = ButtonDefaults.shapes()) { Text("安装") }
            release != null -> FilledTonalButton(onClick = { downloadAndInstall(release) }, enabled = !busy, shapes = ButtonDefaults.shapes()) { Text("下载并安装") }
            else -> FilledTonalButton(onClick = { check(quiet = false) }, enabled = !busy, shapes = ButtonDefaults.shapes()) { Text("检查更新") }
        }
    }
    ListRow("更新镜像", "连不上 GitHub 时从这些地址检查和下载", onClick = { editingMirrors = true })

    if (editingMirrors) {
        MirrorsDialog(
            initial = (loadMirrors(context) ?: Updater.BUILT_IN_MIRRORS).joinToString("\n"),
            onDismiss = { editingMirrors = false },
            onSave = { mirrors ->
                saveMirrors(context, mirrors)
                editingMirrors = false
                status = if (mirrors == null) "已恢复内置镜像列表" else "已保存 ${mirrors.size} 个镜像"
            },
        )
    }
}

@Composable
private fun MirrorsDialog(initial: String, onDismiss: () -> Unit, onSave: (List<String>?) -> Unit) {
    var text by remember { mutableStateOf(initial) }
    val mirrors = text.lines().map { it.trim() }.filter { it.isNotEmpty() }
    val invalid = mirrors.firstOrNull { !it.startsWith("https://") }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("更新镜像") },
        text = {
            OutlinedTextField(
                value = text,
                onValueChange = { text = it },
                label = { Text("每行一个地址前缀，留空保存即恢复内置列表") },
                supportingText = invalid?.let { { Text("必须以 https:// 开头：$it") } },
                isError = invalid != null,
                minLines = 4,
                maxLines = 8,
                modifier = Modifier.fillMaxWidth(),
            )
        },
        confirmButton = {
            // Left as it was, it stays the built-in one, which later versions keep up to date.
            TextButton(onClick = { onSave(mirrors.takeUnless { it.isEmpty() || it == Updater.BUILT_IN_MIRRORS }) }, enabled = invalid == null, shapes = ButtonDefaults.shapes()) { Text("保存") }
        },
        dismissButton = { TextButton(onClick = onDismiss, shapes = ButtonDefaults.shapes()) { Text("取消") } },
    )
}

private const val PREFS = "mousesar"
private const val MIRRORS_KEY = "update_mirrors"

/** User's 更新镜像 list; null = built-in. */
private fun loadMirrors(context: Context): List<String>? =
    context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(MIRRORS_KEY, null)?.lines()

private fun saveMirrors(context: Context, mirrors: List<String>?) =
    context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit {
        if (mirrors == null) remove(MIRRORS_KEY) else putString(MIRRORS_KEY, mirrors.joinToString("\n"))
    }

private fun currentVersion(context: Context): AppVersion =
    runCatching { AppVersion.parse(context.packageManager.getPackageInfo(context.packageName, 0).versionName!!) }
        .getOrDefault(AppVersion(0, 0, 0))

/** Opens the system installer for [apk]; returns a message instead if 安装未知应用 must be allowed first. */
private fun install(context: Context, apk: File): String? {
    if (!context.packageManager.canRequestPackageInstalls()) {
        context.startActivity(
            Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${context.packageName}"))
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
        )
        return "请允许 Mouse SAR 安装未知应用，然后点“安装”"
    }
    val uri = FileProvider.getUriForFile(context, "${context.packageName}.updates", apk)
    context.startActivity(
        Intent(Intent.ACTION_VIEW)
            .setDataAndType(uri, "application/vnd.android.package-archive")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK),
    )
    return null
}

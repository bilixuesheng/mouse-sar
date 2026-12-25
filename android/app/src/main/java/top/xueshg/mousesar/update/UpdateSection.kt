package top.xueshg.mousesar.update

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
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
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.core.update.Updater
import top.xueshg.mousesar.ui.ListRow
import top.xueshg.mousesar.ui.ProgressLine

/** 应用内更新, rows of a SettingGroup: checks on open, 下载并安装 the APK from the fastest source, 镜像 editor. */
@Composable
fun UpdateSection() {
    val context = LocalContext.current.applicationContext
    var editingMirrors by remember { mutableStateOf(false) }

    LaunchedEffect(Unit) { AppUpdate.check(context, quiet = true) }

    val release = AppUpdate.available
    val apk = AppUpdate.downloaded
    UpdateRow(AppUpdate.status ?: "当前版本 ${currentVersion(context)}", AppUpdate.downloading, AppUpdate.part) {
        when {
            apk != null -> FilledTonalButton(onClick = { AppUpdate.install(context, apk) }, shapes = ButtonDefaults.shapes()) { Text("安装") }
            release != null -> FilledTonalButton(onClick = { AppUpdate.download(context, release) }, enabled = !AppUpdate.busy, shapes = ButtonDefaults.shapes()) { Text("下载并安装") }
            else -> FilledTonalButton(onClick = { AppUpdate.check(context, quiet = false) }, enabled = !AppUpdate.busy, shapes = ButtonDefaults.shapes()) { Text("检查更新") }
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
                AppUpdate.status = if (mirrors == null) "已恢复内置镜像列表" else "已保存 ${mirrors.size} 个镜像"
            },
        )
    }
}

/** [part]: how much of the download is there, from 0 to 1; null while that is not known. */
@Composable
internal fun UpdateRow(status: String, downloading: Boolean, part: Float?, button: @Composable RowScope.() -> Unit) = ListRow(
    "Mouse SAR", status,
    detail = {
        // Leaves slowly enough for the bar to arrive at its end.
        AnimatedVisibility(downloading, enter = fadeIn() + expandVertically(), exit = fadeOut() + shrinkVertically()) {
            ProgressLine(part, Modifier.padding(top = 8.dp))
        }
    },
    trailing = button,
)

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

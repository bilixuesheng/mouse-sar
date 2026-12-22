package top.xueshg.mousesar.transfer

import android.Manifest
import android.net.Uri
import android.text.format.Formatter
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.animateContentSize
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.ripple
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.POPUP_CONTAINER
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.core.protocol.SetClipboardSync
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.PageRow
import top.xueshg.mousesar.ui.SettingGroup
import top.xueshg.mousesar.ui.SubPageFrame
import top.xueshg.mousesar.ui.SwitchRow
import top.xueshg.mousesar.ui.pressedShape
import top.xueshg.mousesar.ui.sharedContainer

/** Tie each page to the button that opens it. */
const val SEND_CONTAINER = "send"
const val BROWSE_CONTAINER = "browse"

/** 互传: photos, files and the clipboard to the 电脑端 and back, its disks, 弹窗消息, and every file on its way. */
@Composable
fun SendPage(onPopup: () -> Unit, onBrowse: () -> Unit, onBack: () -> Unit) {
    val context = LocalContext.current
    val settings = AppSettings.get(context)
    val transfers by Transfers.list.collectAsState()
    val send = { uris: List<Uri> -> if (uris.isNotEmpty()) Transfers.sendFiles(context, uris) }
    val photos = rememberLauncherForActivityResult(ActivityResultContracts.PickMultipleVisualMedia(), send)
    val files = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments(), send)
    val storage = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {}
    LaunchedEffect(Unit) { if (PhoneFiles.needsPermission(context)) storage.launch(Manifest.permission.WRITE_EXTERNAL_STORAGE) }

    SubPageFrame("互传", onBack, Modifier.sharedContainer(SEND_CONTAINER, page = true)) {
        Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Tile("发照片和视频", MouseSarIcons.Photo, Modifier.weight(1f)) {
                    photos.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo))
                }
                Tile("发文件", MouseSarIcons.File, Modifier.weight(1f)) { files.launch(arrayOf("*/*")) }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Tile("把手机剪贴板\n发给电脑", MouseSarIcons.ClipboardOut, Modifier.weight(1f)) { Transfers.sendClipboard(context) }
                Tile("把电脑剪贴板\n拿到手机", MouseSarIcons.ClipboardIn, Modifier.weight(1f)) { Transfers.fetchClipboard() }
            }
            WideTile("浏览电脑磁盘", "把电脑上的文件拿到手机，或放进任意文件夹", MouseSarIcons.Drive, Modifier.sharedContainer(BROWSE_CONTAINER), onBrowse)
        }
        SettingGroup(note = "安卓不允许后台读取剪贴板：在别处复制的内容，回到 Mouse SAR 时才会发给电脑；电脑上复制的会马上到手机。") {
            SwitchRow("剪贴板自动同步", "一边复制文字，另一边直接粘贴", settings.clipboardSync) {
                settings.clipboardSync = it
                ConnectionManager.send(listOf(SetClipboardSync(it)))
                if (it) Transfers.syncClipboard(context)
            }
            PageRow("弹窗消息", "在电脑上弹出一段文字", MouseSarIcons.Message, Modifier.sharedContainer(POPUP_CONTAINER), onPopup)
        }
        SettingGroup(
            "文件",
            note = if (transfers.isEmpty()) "还没有传过文件。在别的应用里点“分享”，选 Mouse SAR 也能发到电脑；电脑发来的文件在“${PhoneFiles.PLACE}”。"
            else "电脑发来的文件在“${PhoneFiles.PLACE}”，点一下就能打开。",
        ) {
            transfers.forEach { TransferRow(it) }
        }
        if (transfers.any { it.state == TransferState.Done || it.state == TransferState.Failed }) {
            TextButton(onClick = Transfers::clearFinished, modifier = Modifier.align(Alignment.CenterHorizontally), shapes = ButtonDefaults.shapes()) { Text("清除已结束的记录") }
        }
    }
}

@Composable
private fun Tile(label: String, icon: ImageVector, modifier: Modifier, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    val touches = remember { MutableInteractionSource() }
    Surface(onClick, modifier.heightIn(min = 112.dp), shape = pressedShape(touches, resting = 28.dp, pressed = 16.dp), color = colors.primaryContainer, interactionSource = touches) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.SpaceBetween) {
            Icon(icon, null, Modifier.size(28.dp), tint = colors.onPrimaryContainer)
            Spacer(Modifier.size(12.dp))
            Text(label, style = MaterialTheme.typography.titleSmall, color = colors.onPrimaryContainer, minLines = 1)
        }
    }
}

@Composable
private fun WideTile(label: String, description: String, icon: ImageVector, modifier: Modifier, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    val touches = remember { MutableInteractionSource() }
    Surface(onClick, modifier.fillMaxWidth(), shape = pressedShape(touches, resting = 28.dp, pressed = 16.dp), color = colors.primaryContainer, interactionSource = touches) {
        Row(Modifier.padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(icon, null, Modifier.size(28.dp), tint = colors.onPrimaryContainer)
            Spacer(Modifier.size(16.dp))
            Column(Modifier.weight(1f)) {
                Text(label, style = MaterialTheme.typography.titleSmall, color = colors.onPrimaryContainer)
                Text(description, style = MaterialTheme.typography.bodySmall, color = colors.onPrimaryContainer)
            }
            Icon(MouseSarIcons.Forward, null, Modifier.size(20.dp), tint = colors.onPrimaryContainer)
        }
    }
}

/** One file: what became of it, how far it is, and what can be done about it. Tapping one that is here opens it. */
@Composable
internal fun TransferRow(transfer: Transfer) {
    val context = LocalContext.current
    val colors = MaterialTheme.colorScheme
    val over = transfer.state == TransferState.Done || transfer.state == TransferState.Failed
    val canOpen = transfer.uri != null && transfer.state == TransferState.Done
    val touches = remember { MutableInteractionSource() }
    Column(
        Modifier
            .fillMaxWidth()
            .clip(pressedShape(touches, resting = 4.dp, pressed = 28.dp))
            .background(colors.surfaceContainerLow)
            .then(if (canOpen) Modifier.clickable(touches, ripple(), role = Role.Button, onClickLabel = "打开") { Transfers.open(context, transfer) } else Modifier)
            .animateContentSize()
            .padding(start = 16.dp, end = 6.dp, top = 10.dp, bottom = 10.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(40.dp).background(colors.secondaryContainer, CircleShape), contentAlignment = Alignment.Center) {
                Icon(if (transfer.incoming) MouseSarIcons.ArrowDown else MouseSarIcons.ArrowUp, null, Modifier.size(20.dp), tint = colors.onSecondaryContainer)
            }
            Spacer(Modifier.size(14.dp))
            Column(Modifier.weight(1f)) {
                Text(transfer.name, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.MiddleEllipsis)
                Text(
                    describe(transfer) { Formatter.formatShortFileSize(context, it) },
                    style = MaterialTheme.typography.bodyMedium,
                    color = if (transfer.state == TransferState.Failed) colors.error else colors.onSurfaceVariant,
                )
            }
            when {
                !over -> IconButton(onClick = { Transfers.cancel(transfer.id) }, modifier = Modifier.semantics { contentDescription = "取消" }, shapes = IconButtonDefaults.shapes()) { Icon(MouseSarIcons.Close, null) }
                transfer.state == TransferState.Failed && Transfers.canRetry(transfer) ->
                    TextButton(onClick = { Transfers.retry(context, transfer) }, shapes = ButtonDefaults.shapes()) { Text(if (transfer.incoming) "重试" else "重发") }
            }
        }
        if (transfer.state == TransferState.Running) {
            val bar = Modifier.fillMaxWidth().padding(top = 10.dp, end = 10.dp)
            if (transfer.size > 0) LinearProgressIndicator({ (transfer.moved.toFloat() / transfer.size).coerceIn(0f, 1f) }, bar) else LinearProgressIndicator(bar)
        }
    }
}

internal fun describe(transfer: Transfer, size: (Long) -> String): String {
    val whole = if (transfer.size >= 0) size(transfer.size) else null
    return when (transfer.state) {
        TransferState.Waiting -> listOfNotNull("等待中", whole).joinToString(" · ")
        TransferState.Running -> if (whole != null) "${size(transfer.moved)} / $whole" else size(transfer.moved)
        TransferState.Done -> listOfNotNull(if (transfer.incoming) "已收到" else "已发到电脑", whole).joinToString(" · ")
        TransferState.Failed -> transfer.problem ?: "没有传完"
    }
}

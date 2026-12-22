package top.xueshg.mousesar.settings

import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.ImeAction
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.core.protocol.SetDeviceName
import top.xueshg.mousesar.ui.ListRow
import top.xueshg.mousesar.ui.MouseSarIcons

/** Longest 设备名称 the phone lets you type; the 电脑端 cuts anything longer than 64 characters. */
const val MAX_DEVICE_NAME = 32

/** 设备名称: how the 电脑端 lists this phone and labels its 独立光标. Changes reach a connected 电脑端 at once. */
@Composable
fun DeviceNameSetting() {
    val context = LocalContext.current
    val settings = AppSettings.get(context)
    val systemName = remember { ConnectionManager.systemDeviceName(context) }
    var editing by rememberSaveable { mutableStateOf(false) }
    ListRow(
        title = "设备名称",
        subtitle = settings.deviceName.ifBlank { "$systemName（系统名称）" } + "，电脑上显示的名字",
        icon = MouseSarIcons.Phone,
        onClick = { editing = true },
    )
    if (editing) {
        DeviceNameDialog(
            current = settings.deviceName,
            placeholder = systemName,
            onDismiss = { editing = false },
            onSave = { name ->
                editing = false
                settings.deviceName = name
                ConnectionManager.send(listOf(SetDeviceName(ConnectionManager.deviceName(context))))
            },
        )
    }
}

@Composable
private fun DeviceNameDialog(current: String, placeholder: String, onDismiss: () -> Unit, onSave: (String) -> Unit) {
    var text by rememberSaveable { mutableStateOf(current) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("设备名称") },
        text = {
            OutlinedTextField(
                value = text,
                // Not through the middle of an emoji.
                onValueChange = { text = it.replace("\n", "").take(MAX_DEVICE_NAME).dropLastWhile(Char::isHighSurrogate) },
                singleLine = true,
                placeholder = { Text(placeholder, color = MaterialTheme.colorScheme.onSurfaceVariant) },
                supportingText = { Text("留空就用系统名称 · ${text.length}/$MAX_DEVICE_NAME") },
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done),
            )
        },
        confirmButton = { TextButton(onClick = { onSave(text.trim()) }, shapes = ButtonDefaults.shapes()) { Text("保存") } },
        dismissButton = { TextButton(onClick = onDismiss, shapes = ButtonDefaults.shapes()) { Text("取消") } },
    )
}

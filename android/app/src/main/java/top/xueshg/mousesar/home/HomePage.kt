package top.xueshg.mousesar.home

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import kotlinx.coroutines.launch
import top.xueshg.mousesar.PopupComposeDialog
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.connection.Discovery
import top.xueshg.mousesar.connection.PairedPc
import top.xueshg.mousesar.connection.PairedPcs
import top.xueshg.mousesar.core.pairing.PairingInvite
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.shell.CursorMode
import top.xueshg.mousesar.ui.Hint
import top.xueshg.mousesar.ui.ListRow
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.PageTitle
import top.xueshg.mousesar.ui.SectionCard

/** Where a PIN dialog connects: a discovered 电脑端, or an address the user types. */
private data class PinTarget(val name: String?, val host: String, val port: Int)

/**
 * 主页: the current 电脑端 (光标模式, 弹窗消息, 悬浮窗, 断开) when connected; pairing (扫码 / PIN); 已配对 and nearby
 * 电脑端. Connects automatically, once per app start, to the most recent 已配对 电脑端 it can hear.
 */
@Composable
fun HomePage(padding: PaddingValues, openFloating: () -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val paired by PairedPcs.get(context).all.collectAsState()
    val discovered by Discovery.pcs(context).collectAsState()
    val state by ConnectionManager.state.collectAsState()
    var error by remember { mutableStateOf<String?>(null) }
    var pinTarget by remember { mutableStateOf<PinTarget?>(null) }
    var removing by remember { mutableStateOf<PairedPc?>(null) }
    var composingPopup by remember { mutableStateOf(false) }
    val busy = state is ConnectionManager.State.Connecting
    val connectedFingerprint = (state as? ConnectionManager.State.Connected)?.pc?.fingerprint

    LaunchedEffect(discovered, paired) {
        if (ConnectionManager.autoConnectTried || state != ConnectionManager.State.Idle) return@LaunchedEffect
        val pc = paired.firstOrNull { p -> discovered.any { it.fingerprint == p.fingerprint } } ?: return@LaunchedEffect
        val host = discovered.first { it.fingerprint == pc.fingerprint }.host
        error = null
        scope.launch { error = ConnectionManager.connect(context, pc, host) }
    }

    fun run(action: suspend () -> String?) {
        error = null
        scope.launch { error = action() }
    }

    val scanner = rememberLauncherForActivityResult(ScanContract()) { result ->
        val text = result.contents ?: return@rememberLauncherForActivityResult
        val invite = PairingInvite.parse(text)
        if (invite == null) error = "这不是 Mouse SAR 的配对二维码" else run { ConnectionManager.pairWithQr(context, invite) }
    }

    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(padding).padding(horizontal = 16.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        PageTitle("Mouse SAR", "用手机控制电脑")
        when (val s = state) {
            is ConnectionManager.State.Connected -> CurrentPc(s.pc.name, "已连接 · ${s.pc.host}", { composingPopup = true }, openFloating)
            is ConnectionManager.State.Reconnecting -> CurrentPc(s.pc.name, "连接断开了，正在重连…", { composingPopup = true }, openFloating)
            is ConnectionManager.State.Connecting -> SectionCard { Text("正在连接 ${s.pcName}…", color = MaterialTheme.colorScheme.primary) }
            ConnectionManager.State.Idle -> Unit
        }
        error?.let { Text(it, color = MaterialTheme.colorScheme.error, modifier = Modifier.padding(horizontal = 6.dp)) }

        SectionCard("配对新电脑") {
            Hint("在电脑上打开 Mouse SAR，扫主窗口上的二维码最快；扫不了就输入电脑显示的 PIN。")
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Button(enabled = !busy, onClick = {
                    scanner.launch(
                        ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE)
                            .setPrompt("扫描电脑端主窗口上的二维码").setBeepEnabled(false).setOrientationLocked(false),
                    )
                }) {
                    Icon(MouseSarIcons.Scan, null, Modifier.size(18.dp))
                    Spacer(Modifier.size(8.dp))
                    Text("扫码配对")
                }
                FilledTonalButton(enabled = !busy, onClick = { pinTarget = PinTarget(null, "", ProtocolCodec.DEFAULT_PORT) }) {
                    Icon(MouseSarIcons.Dialpad, null, Modifier.size(18.dp))
                    Spacer(Modifier.size(8.dp))
                    Text("输入地址")
                }
            }
        }

        SectionCard("已配对的电脑") {
            if (paired.isEmpty()) Hint("还没有配对过电脑。")
            paired.forEach { pc ->
                val online = discovered.firstOrNull { it.fingerprint == pc.fingerprint }
                val current = pc.fingerprint == connectedFingerprint
                ListRow(
                    title = pc.name,
                    subtitle = when {
                        current -> "正在使用"
                        online != null -> "在线 · ${online.host} · 点按连接"
                        else -> "不在线 · 上次 ${pc.host}"
                    },
                    icon = MouseSarIcons.Pc,
                    enabled = !busy && !current,
                    onClick = { run { ConnectionManager.connect(context, pc, online?.host ?: pc.host) } },
                    trailing = { TextButton(onClick = { removing = pc }, enabled = !busy) { Text("移除") } },
                )
            }
        }

        val nearby = discovered.filter { d -> paired.none { it.fingerprint == d.fingerprint } }
        SectionCard("附近的电脑") {
            if (nearby.isEmpty()) Hint("正在查找同一 Wi‑Fi 下运行着 Mouse SAR 的电脑…")
            nearby.forEach { pc ->
                ListRow(pc.pcName, "${pc.host} · 点按输入 PIN 配对", MouseSarIcons.Pc, enabled = !busy, onClick = {
                    pinTarget = PinTarget(pc.pcName, pc.host, pc.port)
                })
            }
        }
        Spacer(Modifier.height(8.dp))
    }

    pinTarget?.let { target ->
        PinDialog(target, onDismiss = { pinTarget = null }) { host, port, pin ->
            pinTarget = null
            run { ConnectionManager.pairWithPin(context, host, port, pin) }
        }
    }
    removing?.let { pc ->
        AlertDialog(
            onDismissRequest = { removing = null },
            title = { Text("移除“${pc.name}”？") },
            text = { Text("这台手机会忘记它。要让电脑端也忘记这台手机，请在电脑端主窗口里移除。") },
            confirmButton = {
                TextButton(onClick = {
                    if (pc.fingerprint == connectedFingerprint) ConnectionManager.disconnect()
                    PairedPcs.get(context).remove(pc.fingerprint)
                    removing = null
                }) { Text("移除") }
            },
            dismissButton = { TextButton(onClick = { removing = null }) { Text("取消") } },
        )
    }
    if (composingPopup) {
        PopupComposeDialog(onSend = { ConnectionManager.send(listOf(it)) }, onDismiss = { composingPopup = false })
    }
}

/** The connected 电脑端: its 光标模式 and quick actions. */
@Composable
private fun CurrentPc(name: String, status: String, onPopup: () -> Unit, openFloating: () -> Unit) {
    val settings = AppSettings.get(LocalContext.current)
    val colors = MaterialTheme.colorScheme
    SectionCard(color = colors.primaryContainer) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(MouseSarIcons.Pc, null, Modifier.size(32.dp), tint = colors.onPrimaryContainer)
            Spacer(Modifier.size(12.dp))
            Column(Modifier.weight(1f)) {
                Text(name, style = MaterialTheme.typography.titleLarge, color = colors.onPrimaryContainer)
                Text(status, style = MaterialTheme.typography.bodyMedium, color = colors.onPrimaryContainer.copy(alpha = 0.8f))
            }
        }
        Text("光标模式", style = MaterialTheme.typography.labelLarge, color = colors.onPrimaryContainer)
        val mode = if (settings.independentCursor) CursorMode.Independent else CursorMode.Takeover
        SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth()) {
            CursorMode.entries.forEachIndexed { index, item ->
                SegmentedButton(
                    selected = mode == item,
                    onClick = {
                        settings.independentCursor = item == CursorMode.Independent
                        ConnectionManager.send(settings.cursorMessages())
                    },
                    shape = SegmentedButtonDefaults.itemShape(index, CursorMode.entries.size),
                ) { Text(item.label) }
            }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            QuickAction("弹窗消息", MouseSarIcons.Message, onPopup)
            QuickAction("悬浮窗", MouseSarIcons.Floating, openFloating)
            QuickAction("断开", MouseSarIcons.Power) { ConnectionManager.disconnect() }
        }
    }
}

@Composable
private fun QuickAction(label: String, icon: androidx.compose.ui.graphics.vector.ImageVector, onClick: () -> Unit) {
    FilledTonalButton(onClick = onClick, modifier = Modifier.widthIn(min = 0.dp), contentPadding = PaddingValues(horizontal = 14.dp, vertical = 10.dp)) {
        Icon(icon, null, Modifier.size(18.dp))
        Spacer(Modifier.size(6.dp))
        Text(label)
    }
}

@Composable
private fun PinDialog(target: PinTarget, onDismiss: () -> Unit, onPair: (host: String, port: Int, pin: String) -> Unit) {
    var host by remember { mutableStateOf(target.host) }
    var port by remember { mutableStateOf(target.port.toString()) }
    var pin by remember { mutableStateOf("") }
    val manual = target.name == null
    val portNumber = port.toIntOrNull()?.takeIf { it in 1..65535 }
    AlertDialog(
        onDismissRequest = onDismiss,
        icon = { Icon(MouseSarIcons.Dialpad, null) },
        title = { Text(target.name?.let { "与“$it”配对" } ?: "输入电脑端地址") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (manual) {
                    OutlinedTextField(
                        host, { host = it.trim() }, label = { Text("电脑端 IP") }, singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                    )
                    OutlinedTextField(
                        port, { port = it.filter(Char::isDigit).take(5) }, label = { Text("端口") }, singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    )
                }
                OutlinedTextField(
                    pin, { pin = it.filter(Char::isDigit).take(6) }, label = { Text("电脑端显示的 PIN") }, singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword),
                )
                Text("配对后还要在电脑上点“允许”。", style = MaterialTheme.typography.bodySmall)
            }
        },
        confirmButton = {
            TextButton(
                enabled = pin.length == 6 && host.isNotBlank() && portNumber != null,
                onClick = { onPair(host, portNumber!!, pin) },
            ) { Text("配对") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("取消") } },
    )
}

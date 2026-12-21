package top.xueshg.mousesar

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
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
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.connection.Discovery
import top.xueshg.mousesar.connection.PairedPc
import top.xueshg.mousesar.connection.PairedPcs
import top.xueshg.mousesar.core.discovery.DiscoveredPc
import top.xueshg.mousesar.core.pairing.PairingInvite
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import top.xueshg.mousesar.update.UpdateSection

/** Where a PIN dialog connects: a discovered 电脑端, or an address the user types. */
private data class PinTarget(val name: String?, val host: String, val port: Int)

/**
 * 首页: 已配对 电脑端 (tap to connect), 电脑端 found on the LAN (tap to pair by PIN), 扫码配对, a manual address,
 * and 应用内更新.
 */
@Composable
fun HomeScreen() {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val paired by PairedPcs.get(context).all.collectAsState()
    val discovered by Discovery.pcs(context).collectAsState()
    val state by ConnectionManager.state.collectAsState()
    var error by remember { mutableStateOf<String?>(null) }
    var pinTarget by remember { mutableStateOf<PinTarget?>(null) }
    var removing by remember { mutableStateOf<PairedPc?>(null) }
    val busy = state is ConnectionManager.State.Connecting

    // 自动连接: once per app start, connect to the most recently used 已配对 电脑端 as soon as it is heard on the LAN.
    LaunchedEffect(discovered, paired) {
        if (ConnectionManager.autoConnectTried || state != ConnectionManager.State.Idle) return@LaunchedEffect
        val pc = paired.firstOrNull { p -> discovered.any { it.fingerprint == p.fingerprint } } ?: return@LaunchedEffect
        val host = discovered.first { it.fingerprint == pc.fingerprint }.host
        run { ConnectionManager.connect(context, pc, host) }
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

    Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.surface) {
        Column(
            Modifier.safeDrawingPadding().verticalScroll(rememberScrollState()).padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text("Mouse SAR", style = MaterialTheme.typography.headlineMedium)
            (state as? ConnectionManager.State.Connecting)?.let {
                Text("正在连接 ${it.pcName}…", color = MaterialTheme.colorScheme.primary)
            }
            error?.let { Text(it, color = MaterialTheme.colorScheme.error) }

            SectionCard("已配对的电脑") {
                if (paired.isEmpty()) Hint("还没有配对过电脑。扫描电脑端主窗口上的二维码，或在下面选一台附近的电脑输入 PIN。")
                paired.forEach { pc ->
                    val online = discovered.firstOrNull { it.fingerprint == pc.fingerprint }
                    PcRow(
                        title = pc.name,
                        subtitle = if (online != null) "在线 · ${online.host}" else "上次地址 ${pc.host}",
                        enabled = !busy,
                        onClick = { run { ConnectionManager.connect(context, pc, online?.host ?: pc.host) } },
                        trailing = { TextButton(onClick = { removing = pc }, enabled = !busy) { Text("移除") } },
                    )
                }
            }

            val nearby = discovered.filter { d -> paired.none { it.fingerprint == d.fingerprint } }
            SectionCard("附近的电脑") {
                if (nearby.isEmpty()) Hint("正在查找同一 Wi‑Fi 下运行着 Mouse SAR 的电脑…")
                nearby.forEach { pc: DiscoveredPc ->
                    PcRow(pc.pcName, "${pc.host} · 点按输入 PIN 配对", enabled = !busy, onClick = {
                        pinTarget = PinTarget(pc.pcName, pc.host, pc.port)
                    })
                }
            }

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(enabled = !busy, onClick = {
                    scanner.launch(
                        ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE)
                            .setPrompt("扫描电脑端主窗口上的二维码").setBeepEnabled(false).setOrientationLocked(false),
                    )
                }) { Text("扫码配对") }
                OutlinedButton(enabled = !busy, onClick = { pinTarget = PinTarget(null, "", ProtocolCodec.DEFAULT_PORT) }) {
                    Text("手动输入地址")
                }
            }

            UpdateSection()
        }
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
                TextButton(onClick = { PairedPcs.get(context).remove(pc.fingerprint); removing = null }) { Text("移除") }
            },
            dismissButton = { TextButton(onClick = { removing = null }) { Text("取消") } },
        )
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

@Composable
private fun SectionCard(title: String, content: @Composable () -> Unit) {
    Card(
        Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceContainerLow),
    ) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(title, style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.primary)
            content()
        }
    }
}

@Composable
private fun Hint(text: String) {
    Text(text, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
}

@Composable
private fun PcRow(
    title: String,
    subtitle: String,
    enabled: Boolean,
    onClick: () -> Unit,
    trailing: (@Composable () -> Unit)? = null,
) {
    Surface(onClick = onClick, enabled = enabled, shape = MaterialTheme.shapes.large, color = MaterialTheme.colorScheme.surfaceContainerHigh) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(title, style = MaterialTheme.typography.titleSmall)
                Text(subtitle, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            trailing?.invoke()
        }
    }
}

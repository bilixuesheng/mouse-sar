package top.xueshg.mousesar.home

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.LifecycleStartEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import kotlinx.coroutines.launch
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.connection.Discovery
import top.xueshg.mousesar.connection.PairedPc
import top.xueshg.mousesar.connection.PairedPcs
import top.xueshg.mousesar.core.pairing.PairingInvite
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.ui.Hint
import top.xueshg.mousesar.ui.ListRow
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.PageTitle
import top.xueshg.mousesar.ui.SectionCard
import top.xueshg.mousesar.ui.SettingGroup
import top.xueshg.mousesar.ui.sharedContainer

/**
 * 主页, shown while no 电脑端 is connected: 已配对 and nearby 电脑端, and pairing (扫码 / PIN). Connects automatically,
 * once per app start, to the most recent 已配对 电脑端 it can hear.
 */
@Composable
fun HomePage(padding: PaddingValues, openPairing: (PairTarget) -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val paired by PairedPcs.get(context).all.collectAsState()
    val discovered by Discovery.pcs(context).collectAsStateWithLifecycle()
    val state by ConnectionManager.state.collectAsState()
    var error by remember { mutableStateOf<String?>(null) }
    var removing by remember { mutableStateOf<PairedPc?>(null) }
    val busy = state is ConnectionManager.State.Connecting

    LifecycleStartEffect(discovered, paired) {
        val wanted = AppSettings.get(context).autoConnect && !ConnectionManager.autoConnectTried && state == ConnectionManager.State.Idle
        val pc = if (wanted) paired.firstOrNull { p -> discovered.any { it.fingerprint == p.fingerprint } } else null
        if (pc != null) {
            val host = discovered.first { it.fingerprint == pc.fingerprint }.host
            error = null
            scope.launch { error = ConnectionManager.connect(context, pc, host) }
        }
        onStopOrDispose {}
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
        (state as? ConnectionManager.State.Connecting)?.let {
            SectionCard { Text("正在连接 ${it.pcName}…", color = MaterialTheme.colorScheme.primary) }
        }
        error?.let { SectionCard(color = MaterialTheme.colorScheme.errorContainer) { Text(it, color = MaterialTheme.colorScheme.onErrorContainer) } }

        val pairNew = @Composable {
            SectionCard("配对新电脑") {
                Hint("在电脑上打开 Mouse SAR，扫主窗口上的二维码最快；扫不了就输入电脑显示的 PIN。")
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    Button(enabled = !busy, onClick = {
                        scanner.launch(
                            ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE)
                                .setPrompt("扫描电脑端主窗口上的二维码").setBeepEnabled(false).setOrientationLocked(false),
                        )
                    }, shapes = ButtonDefaults.shapes()) {
                        Icon(MouseSarIcons.Scan, null, Modifier.size(18.dp))
                        Spacer(Modifier.size(8.dp))
                        Text("扫码配对")
                    }
                    FilledTonalButton(enabled = !busy, modifier = Modifier.sharedContainer(PairTarget().key), onClick = { openPairing(PairTarget()) }, shapes = ButtonDefaults.shapes()) {
                        Icon(MouseSarIcons.Dialpad, null, Modifier.size(18.dp))
                        Spacer(Modifier.size(8.dp))
                        Text("输入地址")
                    }
                }
            }
        }
        // Who has paired before is here to connect again: that comes first.
        if (paired.isEmpty()) pairNew()
        else SettingGroup("已配对的电脑") {
            paired.forEach { pc ->
                val online = discovered.firstOrNull { it.fingerprint == pc.fingerprint }
                val connect = { run { ConnectionManager.connect(context, pc, online?.host ?: pc.host) } }
                ListRow(
                    title = pc.name,
                    subtitle = if (online != null) "在线 · ${online.host}" else "没有找到它 · 上次在 ${pc.host}",
                    icon = MouseSarIcons.Pc,
                    enabled = !busy,
                    onClick = connect,
                    trailing = {
                        if (online != null) Button(onClick = connect, enabled = !busy, shapes = ButtonDefaults.shapes()) { Text("连接") }
                        else FilledTonalButton(onClick = connect, enabled = !busy, shapes = ButtonDefaults.shapes()) { Text("连接") }
                        PcMenu(enabled = !busy, onRemove = { removing = pc })
                    },
                )
            }
        }

        val nearby = discovered.filter { d -> paired.none { it.fingerprint == d.fingerprint } }
        SettingGroup("附近的电脑", note = if (nearby.isEmpty()) "正在查找同一 Wi‑Fi 下运行着 Mouse SAR 的电脑…" else null) {
            nearby.forEach { pc ->
                val target = PairTarget(pc.pcName, pc.host, pc.port)
                ListRow(
                    pc.pcName, "${pc.host} · 点按输入 PIN 配对", MouseSarIcons.Pc, enabled = !busy,
                    onClick = { openPairing(target) }, modifier = Modifier.sharedContainer(target.key),
                )
            }
        }
        if (paired.isNotEmpty()) pairNew()
        Spacer(Modifier.height(8.dp))
    }

    removing?.let { pc ->
        AlertDialog(
            onDismissRequest = { removing = null },
            title = { Text("移除“${pc.name}”？") },
            text = { Text("这台手机会忘记它。要让电脑端也忘记这台手机，请在电脑端主窗口里移除。") },
            confirmButton = {
                TextButton(onClick = {
                    PairedPcs.get(context).remove(pc.fingerprint)
                    removing = null
                }, shapes = ButtonDefaults.shapes()) { Text("移除") }
            },
            dismissButton = { TextButton(onClick = { removing = null }, shapes = ButtonDefaults.shapes()) { Text("取消") } },
        )
    }
}

/** What is seldom done to a 已配对 电脑端, behind three dots. */
@Composable
private fun PcMenu(enabled: Boolean, onRemove: () -> Unit) {
    var open by remember { mutableStateOf(false) }
    Box {
        IconButton(onClick = { open = true }, enabled = enabled, modifier = Modifier.semantics { contentDescription = "更多" }, shapes = IconButtonDefaults.shapes()) { Icon(MouseSarIcons.More, null) }
        DropdownMenu(open, onDismissRequest = { open = false }) {
            DropdownMenuItem(text = { Text("移除这台电脑") }, onClick = { open = false; onRemove() })
        }
    }
}

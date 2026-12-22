package top.xueshg.mousesar.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.POPUP_CONTAINER
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.shell.CursorMode
import top.xueshg.mousesar.transfer.SEND_CONTAINER
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.SectionCard
import top.xueshg.mousesar.ui.sharedContainer

/**
 * The 电脑端 this phone is connected to (or reconnecting to): its 光标模式, 互传, 弹窗消息, 悬浮窗 and 断开. Shows nothing
 * otherwise. Connected, the bar has no 主页, so this card heads the 设置 page.
 */
@Composable
fun CurrentPcCard(onSend: () -> Unit, onPopup: () -> Unit, openFloating: () -> Unit) {
    val state by ConnectionManager.state.collectAsState()
    when (val s = state) {
        is ConnectionManager.State.Connected -> CurrentPc(s.pc.name, "已连接 · ${s.pc.host}", onSend, onPopup, openFloating)
        is ConnectionManager.State.Reconnecting -> CurrentPc(s.pc.name, "连接断开了，正在重连…", onSend, onPopup, openFloating)
        else -> return
    }
}

/** The connected 电脑端: its 光标模式 and quick actions. */
@Composable
private fun CurrentPc(name: String, status: String, onSend: () -> Unit, onPopup: () -> Unit, openFloating: () -> Unit) {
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
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            QuickAction("互传", MouseSarIcons.File, Modifier.sharedContainer(SEND_CONTAINER), onSend)
            QuickAction("弹窗消息", MouseSarIcons.Message, Modifier.sharedContainer(POPUP_CONTAINER), onPopup)
            QuickAction("悬浮窗", MouseSarIcons.Floating, onClick = openFloating)
            QuickAction("断开", MouseSarIcons.Power) { ConnectionManager.disconnect() }
        }
    }
}

@Composable
private fun QuickAction(label: String, icon: ImageVector, modifier: Modifier = Modifier, onClick: () -> Unit) {
    FilledTonalButton(onClick = onClick, modifier = modifier.widthIn(min = 0.dp), contentPadding = PaddingValues(horizontal = 14.dp, vertical = 10.dp)) {
        Icon(icon, null, Modifier.size(18.dp))
        Spacer(Modifier.size(6.dp))
        Text(label)
    }
}


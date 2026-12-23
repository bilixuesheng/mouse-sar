package top.xueshg.mousesar.cast

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.core.protocol.DisplayInfo
import top.xueshg.mousesar.core.protocol.WindowCondition
import top.xueshg.mousesar.core.protocol.WindowInfo
import top.xueshg.mousesar.ui.ListRow
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.SettingGroup

/** 投什么: a whole display, or one window to control on its own. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun CastTargetSheet(
    displays: List<DisplayInfo>,
    windows: List<WindowInfo>?,
    display: Int?,
    window: Long?,
    onDisplay: (DisplayInfo) -> Unit,
    onWindow: (WindowInfo) -> Unit,
    onDismiss: () -> Unit,
) {
    ModalBottomSheet(onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = false), containerColor = MaterialTheme.colorScheme.background) {
        Column(Modifier.verticalScroll(rememberScrollState())) { CastTargetList(displays, windows, display, window, onDisplay, onWindow) }
    }
}

/** The contents of [CastTargetSheet]. [windows] is null until the 电脑端 has answered. */
@Composable
internal fun CastTargetList(
    displays: List<DisplayInfo>,
    windows: List<WindowInfo>?,
    display: Int?,
    window: Long?,
    onDisplay: (DisplayInfo) -> Unit,
    onWindow: (WindowInfo) -> Unit,
) {
    Column(Modifier.padding(horizontal = 16.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(20.dp)) {
        SettingGroup("整个屏幕") {
            displays.forEach { d -> TargetRow(d.name, "${d.width}×${d.height}", chosen = window == null && display == d.id) { onDisplay(d) } }
        }
        SettingGroup(
            "单独控制一个窗口",
            note = "只投这个窗口，点击、滚动和打字也只给它。它不用在最前面，被别的窗口挡住也行，不影响电脑上正在用的人。",
        ) {
            when {
                windows == null -> ListRow("正在看电脑上开着哪些窗口…") { CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp) }
                windows.isEmpty() -> ListRow("电脑上没有打开的窗口")
                else -> windows.forEach { w ->
                    val where = if (w.minimized) "已最小化，选它会在后台还原" else "${w.width}×${w.height}"
                    TargetRow(w.title, if (w.program.isBlank() || w.program == w.title) where else "${w.program} · $where", chosen = window == w.id) { onWindow(w) }
                }
            }
        }
    }
}

@Composable
private fun TargetRow(title: String, subtitle: String, chosen: Boolean, onClick: () -> Unit) {
    val mark: (@Composable RowScope.() -> Unit)? =
        if (chosen) ({ Icon(MouseSarIcons.Check, "正在投屏", Modifier.size(22.dp), tint = MaterialTheme.colorScheme.primary) }) else null
    ListRow(title, subtitle, onClick = onClick, titleLines = 1, trailing = mark)
}

/** While one window is controlled: which, how it is doing, putting it in front, and the way back to the whole display. */
@Composable
fun WindowBar(title: String, condition: WindowCondition, inFront: Boolean, onFront: (Boolean) -> Unit, onRestore: () -> Unit, onFold: () -> Unit, onLeave: () -> Unit, modifier: Modifier = Modifier) {
    val colors = MaterialTheme.colorScheme
    val trouble = condition != WindowCondition.Normal
    Surface(modifier.fillMaxWidth(), RoundedCornerShape(18.dp), colors.surfaceContainerHigh) {
        Row(Modifier.heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onFold, modifier = Modifier.semantics { contentDescription = "收起" }, shapes = IconButtonDefaults.shapes()) { Icon(MouseSarIcons.Up, null, Modifier.size(20.dp)) }
            Column(Modifier.weight(1f).padding(vertical = 6.dp)) {
                Text(title, style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(
                    when {
                        condition == WindowCondition.Minimized -> "窗口被最小化了，画面停住了"
                        condition == WindowCondition.IgnoresInput -> "有些操作它在后台不接受"
                        inFront -> "在最前面，用的是真鼠标和键盘"
                        else -> "后台操作，不动电脑上的鼠标"
                    },
                    style = MaterialTheme.typography.bodySmall, color = if (trouble) colors.error else colors.onSurfaceVariant,
                    maxLines = 1, overflow = TextOverflow.Ellipsis,
                )
            }
            when {
                condition == WindowCondition.Minimized -> TextButton(onRestore, shapes = ButtonDefaults.shapes()) { Text("还原") }
                inFront -> TextButton({ onFront(false) }, shapes = ButtonDefaults.shapes()) { Text("回到后台") }
                else -> TextButton({ onFront(true) }, shapes = ButtonDefaults.shapes()) { Text("切到前台") }
            }
            IconButton(onLeave, modifier = Modifier.semantics { contentDescription = "回到整个屏幕" }, shapes = IconButtonDefaults.shapes()) { Icon(MouseSarIcons.Close, null, Modifier.size(20.dp)) }
        }
    }
}

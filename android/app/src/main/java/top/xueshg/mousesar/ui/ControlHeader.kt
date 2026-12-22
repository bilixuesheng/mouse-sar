package top.xueshg.mousesar.ui

import androidx.compose.animation.animateColorAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.ripple
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.shell.CursorMode
import top.xueshg.mousesar.transfer.SEND_CONTAINER

/**
 * The top of the 触控板 and 键盘 pages: which 电脑端 this controls and whether it is there, the 光标模式 (tapping
 * switches it), and a button that opens 互传.
 */
@Composable
fun ControlHeader(onSend: () -> Unit, modifier: Modifier = Modifier) {
    val state by ConnectionManager.state.collectAsState()
    val settings = AppSettings.get(LocalContext.current)
    val (name, there) = when (val s = state) {
        is ConnectionManager.State.Connected -> s.pc.name to true
        is ConnectionManager.State.Reconnecting -> s.pc.name to false
        else -> "" to false
    }
    ControlHeader(name, there, if (settings.independentCursor) CursorMode.Independent else CursorMode.Takeover, {
        settings.independentCursor = !settings.independentCursor
        ConnectionManager.send(settings.cursorMessages())
    }, onSend, modifier)
}

@Composable
internal fun ControlHeader(name: String, there: Boolean, mode: CursorMode, onMode: () -> Unit, onSend: () -> Unit, modifier: Modifier = Modifier) {
    val view = LocalView.current
    val colors = MaterialTheme.colorScheme
    val independent = mode == CursorMode.Independent
    Row(modifier.fillMaxWidth().padding(start = 8.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
        val dot by animateColorAsState(if (there) colors.primary else colors.error, label = "dot")
        Box(Modifier.size(9.dp).background(dot, CircleShape))
        Column(Modifier.weight(1f)) {
            Text(name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (!there) Text("连接断开了，正在重连…", style = MaterialTheme.typography.bodySmall, color = colors.error)
        }
        val touches = remember { MutableInteractionSource() }
        Row(
            Modifier
                .clip(pressedShape(touches, resting = 20.dp, pressed = 12.dp))
                .background(if (independent) colors.primaryContainer else colors.surfaceContainerHigh)
                .clickable(touches, ripple(), role = Role.Switch, onClickLabel = "换成${mode.toggled().label}") {
                    view.buzz()
                    onMode()
                }
                .heightIn(min = 40.dp)
                .padding(horizontal = 14.dp),
            Arrangement.spacedBy(6.dp), Alignment.CenterVertically,
        ) {
            val content = if (independent) colors.onPrimaryContainer else colors.onSurfaceVariant
            Icon(MouseSarIcons.Cursor, null, Modifier.size(16.dp), tint = content)
            Text(mode.label, style = MaterialTheme.typography.labelLarge, color = content)
        }
        FilledTonalIconButton(onSend, modifier = Modifier.sharedContainer(SEND_CONTAINER).semantics { contentDescription = "互传" }, shapes = IconButtonDefaults.shapes()) { Icon(MouseSarIcons.Plus, null) }
    }
}

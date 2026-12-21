package top.xueshg.mousesar.shell

import android.os.Build
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.calculateEndPadding
import androidx.compose.foundation.layout.calculateStartPadding
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.BlurEffect
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.TileMode
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.graphics.layer.GraphicsLayer
import androidx.compose.ui.graphics.layer.drawLayer
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.PopupComposeDialog
import top.xueshg.mousesar.core.protocol.PopupMessage
import top.xueshg.mousesar.settings.SectionTitle
import top.xueshg.mousesar.settings.SettingsDialog

/** Space reserved for the nav bar (thickness + margin) and the top-right entries, so mode screens can keep controls clear. */
private val NavBarReserve = 88.dp
private val TopEntriesReserve = 60.dp

/**
 * 控制页外壳: the mode screen fills the window; a 毛玻璃 capsule nav bar (bottom in portrait, left in landscape)
 * switches [ControlMode]; the top-right entries are 光标模式, 弹窗消息 and 设置.
 *
 * [content] draws the screen for the given mode. It may draw under the bars (they are glass); put interactive
 * controls inside the given [PaddingValues].
 */
@Composable
fun ControlShell(
    mode: ControlMode,
    onModeChange: (ControlMode) -> Unit,
    cursorMode: CursorMode,
    onCursorModeChange: (CursorMode) -> Unit,
    onDisconnect: () -> Unit,
    onSendPopup: (PopupMessage) -> Unit,
    banner: String? = null,
    onOpenFloating: () -> Unit = {},
    content: @Composable (mode: ControlMode, contentPadding: PaddingValues) -> Unit,
) {
    var dialog by rememberSaveable { mutableStateOf<ShellDialog?>(null) }
    val haptics = LocalHapticFeedback.current
    fun click(action: () -> Unit) {
        haptics.performHapticFeedback(HapticFeedbackType.ContextClick)
        action()
    }

    BoxWithConstraints(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface)) {
        val placement = navBarPlacement(constraints.maxWidth, constraints.maxHeight)
        val glass = remember { glassStyle(Build.VERSION.SDK_INT) }
        val backdrop = rememberGraphicsLayer()
        val backdropOrigin = remember { mutableStateOf(Offset.Zero) }

        // Mode screen, recorded into [backdrop] so the glass surfaces can blur what is behind them.
        Box(
            Modifier
                .fillMaxSize()
                .onGloballyPositioned { backdropOrigin.value = it.positionInRoot() }
                .drawWithContent {
                    backdrop.record { this@drawWithContent.drawContent() }
                    drawLayer(backdrop)
                },
        ) {
            content(mode, contentPadding(placement))
        }

        GlassCapsule(
            backdrop, backdropOrigin.value, glass,
            Modifier.align(Alignment.TopEnd).windowInsetsPadding(WindowInsets.safeDrawing).padding(12.dp),
        ) {
            Row(Modifier.padding(4.dp)) {
                CapsuleButton(cursorMode.label) { click { onCursorModeChange(cursorMode.toggled()) } }
                CapsuleButton("弹窗消息") { click { dialog = ShellDialog.PopupMessage } }
                CapsuleButton("悬浮窗") { click(onOpenFloating) }
                CapsuleButton("设置") { click { dialog = ShellDialog.Settings } }
            }
        }

        // Connection status, e.g. 正在重连: tap to give up and go back to the 首页.
        if (banner != null) {
            Surface(
                onClick = { click(onDisconnect) },
                shape = CircleShape,
                color = MaterialTheme.colorScheme.errorContainer,
                contentColor = MaterialTheme.colorScheme.onErrorContainer,
                modifier = Modifier.align(Alignment.TopStart).windowInsetsPadding(WindowInsets.safeDrawing).padding(12.dp),
            ) {
                Text("$banner 点按断开", Modifier.padding(horizontal = 16.dp, vertical = 10.dp), style = MaterialTheme.typography.labelLarge)
            }
        }

        val barAlignment = if (placement == NavBarPlacement.Bottom) Alignment.BottomCenter else Alignment.CenterStart
        GlassCapsule(
            backdrop, backdropOrigin.value, glass,
            Modifier.align(barAlignment).windowInsetsPadding(WindowInsets.safeDrawing).padding(12.dp),
        ) {
            val items: @Composable () -> Unit = {
                ControlMode.entries.forEach { item ->
                    NavItem(item.label, selected = item == mode) { click { onModeChange(item) } }
                }
            }
            if (placement == NavBarPlacement.Bottom) {
                Row(Modifier.padding(6.dp), horizontalArrangement = Arrangement.spacedBy(4.dp)) { items() }
            } else {
                Column(Modifier.padding(6.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) { items() }
            }
        }
    }

    when (dialog) {
        ShellDialog.PopupMessage -> PopupComposeDialog(onSend = onSendPopup, onDismiss = { dialog = null })
        ShellDialog.Settings -> SettingsDialog(onDismiss = { dialog = null }) {
            SectionTitle("连接")
            TextButton(onClick = { dialog = null; onDisconnect() }) { Text("断开连接") }
        }
        null -> Unit
    }
}

private enum class ShellDialog { PopupMessage, Settings }

@Composable
private fun contentPadding(placement: NavBarPlacement): PaddingValues {
    val insets = WindowInsets.safeDrawing.asPaddingValues()
    val direction = LocalLayoutDirection.current
    val start = insets.calculateStartPadding(direction)
    val bottom = insets.calculateBottomPadding()
    return PaddingValues(
        start = if (placement == NavBarPlacement.Start) start + NavBarReserve else start,
        top = insets.calculateTopPadding() + TopEntriesReserve,
        end = insets.calculateEndPadding(direction),
        bottom = if (placement == NavBarPlacement.Bottom) bottom + NavBarReserve else bottom,
    )
}

/**
 * Capsule surface with a 毛玻璃 background: on [GlassStyle.Blur] it draws the blurred [backdrop] behind itself,
 * on [GlassStyle.Translucent] it is just a more opaque tint.
 */
@Composable
private fun GlassCapsule(
    backdrop: GraphicsLayer,
    backdropOrigin: Offset,
    style: GlassStyle,
    modifier: Modifier,
    content: @Composable BoxScope.() -> Unit,
) {
    var origin by remember { mutableStateOf(Offset.Zero) }
    val colors = MaterialTheme.colorScheme
    Box(modifier.onGloballyPositioned { origin = it.positionInRoot() }) {
        Box(
            Modifier
                .matchParentSize()
                .clip(CircleShape)
                .then(
                    if (style == GlassStyle.Blur) {
                        Modifier
                            .graphicsLayer {
                                val radius = 24.dp.toPx()
                                renderEffect = BlurEffect(radius, radius, TileMode.Clamp)
                            }
                            .drawBehind {
                                val shift = backdropOrigin - origin
                                translate(shift.x, shift.y) { drawLayer(backdrop) }
                            }
                    } else {
                        Modifier
                    },
                )
                .background(colors.surfaceContainer.copy(alpha = if (style == GlassStyle.Blur) 0.55f else 0.88f))
                .border(1.dp, colors.outlineVariant.copy(alpha = 0.5f), CircleShape),
        )
        content()
    }
}

@Composable
private fun NavItem(label: String, selected: Boolean, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    Surface(
        onClick = onClick,
        shape = CircleShape,
        color = if (selected) colors.secondaryContainer else Color.Transparent,
        contentColor = if (selected) colors.onSecondaryContainer else colors.onSurfaceVariant,
    ) {
        Text(label, Modifier.padding(horizontal = 20.dp, vertical = 12.dp), style = MaterialTheme.typography.labelLarge)
    }
}

@Composable
private fun CapsuleButton(label: String, onClick: () -> Unit) {
    TextButton(onClick = onClick, shape = CircleShape) { Text(label) }
}

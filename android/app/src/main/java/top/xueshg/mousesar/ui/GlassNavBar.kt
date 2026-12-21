package top.xueshg.mousesar.ui

import android.os.Build
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.spring
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.kyant.backdrop.backdrops.LayerBackdrop
import com.kyant.backdrop.drawBackdrop
import com.kyant.backdrop.effects.blur
import com.kyant.backdrop.effects.lens
import com.kyant.backdrop.effects.vibrancy
import com.kyant.shapes.Capsule
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.shell.GlassStyle
import top.xueshg.mousesar.shell.glassStyle

fun AppTab.icon(): ImageVector = when (this) {
    AppTab.Home -> MouseSarIcons.Home
    AppTab.Touchpad -> MouseSarIcons.Touchpad
    AppTab.Keyboard -> MouseSarIcons.Keyboard
    AppTab.Cast -> MouseSarIcons.Cast
    AppTab.Settings -> MouseSarIcons.Settings
}

/** Overrides the glass style (screenshot tests run where RenderEffect does not exist). Null: by Android version. */
val LocalGlassStyle = staticCompositionLocalOf<GlassStyle?> { null }

/**
 * The floating glass capsule that switches tabs (like Ghost Downloader's): Kyant Backdrop blurs (and on Android 13+
 * refracts) whatever page is behind it. Android 9–11 have no RenderEffect, so there it is a tinted capsule and the
 * library's effects are never touched.
 */
@Composable
fun GlassNavBar(
    backdrop: LayerBackdrop,
    tabs: List<AppTab>,
    selected: AppTab,
    onSelect: (AppTab) -> Unit,
    vertical: Boolean,
    modifier: Modifier = Modifier,
) {
    val override = LocalGlassStyle.current
    val style = remember(override) { override ?: glassStyle(Build.VERSION.SDK_INT) }
    val colors = MaterialTheme.colorScheme
    val haptics = LocalHapticFeedback.current
    val glass = if (style == GlassStyle.Translucent) {
        Modifier.clip(CircleShape).background(colors.surfaceContainerHigh.copy(alpha = 0.96f))
    } else {
        Modifier.drawBackdrop(
            backdrop = backdrop,
            shape = { Capsule() },
            effects = {
                vibrancy()
                blur(10.dp.toPx())
                if (style == GlassStyle.Liquid) lens(14.dp.toPx(), 26.dp.toPx())
            },
            onDrawSurface = { drawRect(colors.surfaceContainer.copy(alpha = 0.38f)) },
        )
    }
    Box(modifier.then(glass).border(0.6.dp, colors.outlineVariant.copy(alpha = 0.45f), CircleShape)) {
        val items: @Composable () -> Unit = {
            tabs.forEach { tab ->
                NavItem(tab, tab == selected) {
                    haptics.performHapticFeedback(HapticFeedbackType.ContextClick)
                    onSelect(tab)
                }
            }
        }
        if (vertical) {
            Column(Modifier.padding(6.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) { items() }
        } else {
            Row(Modifier.padding(6.dp), horizontalArrangement = Arrangement.spacedBy(2.dp)) { items() }
        }
    }
}

@Composable
private fun NavItem(tab: AppTab, selected: Boolean, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    val background by animateColorAsState(
        if (selected) colors.secondaryContainer else Color.Transparent,
        spring(stiffness = Spring.StiffnessMediumLow),
        label = "tab background",
    )
    val content by animateColorAsState(
        if (selected) colors.onSecondaryContainer else colors.onSurfaceVariant,
        label = "tab content",
    )
    Surface(onClick = onClick, shape = CircleShape, color = background, contentColor = content) {
        Column(
            Modifier.widthIn(min = 60.dp).padding(horizontal = 10.dp, vertical = 7.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Icon(tab.icon(), contentDescription = tab.label, modifier = Modifier.size(22.dp))
            Spacer(Modifier.height(2.dp))
            Text(tab.label, fontSize = 11.sp, fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Medium)
        }
    }
}

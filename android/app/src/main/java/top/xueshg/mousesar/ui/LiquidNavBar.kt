package top.xueshg.mousesar.ui

import android.os.Build
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.kyant.backdrop.Backdrop
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.shell.hasLiquidGlass
import top.xueshg.mousesar.ui.liquid.LiquidTabs
import top.xueshg.mousesar.ui.liquid.LocalLiquidTabSelected

fun AppTab.icon(): ImageVector = when (this) {
    AppTab.Home -> MouseSarIcons.Home
    AppTab.Touchpad -> MouseSarIcons.Touchpad
    AppTab.Keyboard -> MouseSarIcons.Keyboard
    AppTab.Cast -> MouseSarIcons.Cast
    AppTab.Settings -> MouseSarIcons.Settings
}

/**
 * False draws the bar in plain colours without touching the glass library: below Android 12, where there is no blur
 * and the page behind the glass is not redrawn (seen on Android 9: the bar keeps showing what was scrolled away), and
 * in screenshot tests, whose renderer has no RuntimeShader.
 */
val LocalLiquidGlass = staticCompositionLocalOf { hasLiquidGlass(Build.VERSION.SDK_INT) }

/**
 * The liquid glass tab bar, the same one Ghost Downloader's Android app uses (Kyant's AndroidLiquidGlass): the page
 * behind is blurred and refracted through the capsule, the selected tab sits in a bubble that swells while pressed and
 * can be dragged along the bar. Refraction needs Android 13; below Android 12 there is no glass, but the same motion.
 * It lies along the bottom, or with [vertical] stands at the side.
 */
@Composable
fun LiquidNavBar(
    backdrop: Backdrop,
    tabs: List<AppTab>,
    selected: AppTab,
    onSelect: (AppTab) -> Unit,
    modifier: Modifier = Modifier,
    vertical: Boolean = false,
) {
    val haptics = LocalHapticFeedback.current
    val currentTabs by rememberUpdatedState(tabs)
    val currentSelected by rememberUpdatedState(selected)
    // A different number of tabs, or the other direction, is a different bar: start its animations afresh.
    key(tabs.size, vertical) {
        LiquidTabs(
            selectedTabIndex = { currentTabs.indexOf(currentSelected).coerceAtLeast(0) },
            onTabSelected = { index ->
                currentTabs.getOrNull(index)?.let { tab ->
                    if (tab != currentSelected) haptics.performHapticFeedback(HapticFeedbackType.ContextClick)
                    onSelect(tab)
                }
            },
            backdrop = backdrop.takeIf { LocalLiquidGlass.current },
            tabLabels = tabs.map { it.label },
            vertical = vertical,
            modifier = if (vertical) {
                modifier.heightIn(max = 76.dp * tabs.size).fillMaxHeight()
            } else {
                modifier.widthIn(max = 480.dp).fillMaxWidth(if (tabs.size > 3 || LocalDensity.current.fontScale > 1.3f) 1f else 0.8f)
            },
        ) { index -> TabContent(tabs[index], LocalLiquidTabSelected.current) }
    }
}

@Composable
private fun TabContent(tab: AppTab, highlighted: Boolean) {
    val color = if (highlighted) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant
    Icon(tab.icon(), contentDescription = null, tint = color, modifier = Modifier.size(24.dp))
    Text(
        tab.label,
        color = color,
        style = MaterialTheme.typography.labelSmall,
        fontWeight = if (highlighted) FontWeight.SemiBold else FontWeight.Medium,
        textAlign = TextAlign.Center,
        maxLines = 1,
        overflow = TextOverflow.Ellipsis,
    )
}

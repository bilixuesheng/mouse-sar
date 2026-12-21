package top.xueshg.mousesar.ui

import android.os.Build
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.kyant.backdrop.Backdrop
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.shell.hasLiquidGlass
import top.xueshg.mousesar.ui.liquid.LiquidBottomTab
import top.xueshg.mousesar.ui.liquid.LiquidBottomTabs
import top.xueshg.mousesar.ui.liquid.LocalLiquidTabSelected
import top.xueshg.mousesar.ui.liquid.liquidBottomBarHeight

fun AppTab.icon(): ImageVector = when (this) {
    AppTab.Home -> MouseSarIcons.Home
    AppTab.Touchpad -> MouseSarIcons.Touchpad
    AppTab.Keyboard -> MouseSarIcons.Keyboard
    AppTab.Cast -> MouseSarIcons.Cast
    AppTab.Settings -> MouseSarIcons.Settings
}

/**
 * False draws the bar as a plain tinted capsule without touching the glass library: below Android 12, where there is
 * no blur and the page behind the glass is not redrawn (seen on Android 9: the bar keeps showing what was scrolled
 * away), and in screenshot tests, whose renderer has no RuntimeShader.
 */
val LocalLiquidGlass = staticCompositionLocalOf { hasLiquidGlass(Build.VERSION.SDK_INT) }

/**
 * The liquid glass tab bar, the same one Ghost Downloader's Android app uses (Kyant's AndroidLiquidGlass): the page
 * behind is blurred and refracted through the capsule, the selected tab sits in a glass bubble that swells while
 * pressed and can be dragged across the bar. Refraction needs Android 13; below Android 12 the bar is a [PlainNavBar].
 */
@Composable
fun LiquidNavBar(
    backdrop: Backdrop,
    tabs: List<AppTab>,
    selected: AppTab,
    onSelect: (AppTab) -> Unit,
    modifier: Modifier = Modifier,
) {
    val haptics = LocalHapticFeedback.current
    val currentTabs by rememberUpdatedState(tabs)
    val currentSelected by rememberUpdatedState(selected)
    val select = { tab: AppTab ->
        if (tab != currentSelected) haptics.performHapticFeedback(HapticFeedbackType.ContextClick)
        onSelect(tab)
    }
    val barModifier = modifier
        .widthIn(max = 480.dp)
        .fillMaxWidth(if (tabs.size > 3 || LocalDensity.current.fontScale > 1.3f) 1f else 0.8f)
    if (!LocalLiquidGlass.current) {
        PlainNavBar(tabs, selected, select, barModifier)
        return
    }
    // A different number of tabs is a different bar: start its animations afresh.
    key(tabs.size) {
        LiquidBottomTabs(
            selectedTabIndex = { currentTabs.indexOf(currentSelected).coerceAtLeast(0) },
            onTabSelected = { index -> currentTabs.getOrNull(index)?.let(select) },
            backdrop = backdrop,
            tabLabels = tabs.map { it.label },
            modifier = barModifier,
        ) {
            tabs.forEach { tab -> LiquidBottomTab { TabContent(tab, LocalLiquidTabSelected.current) } }
        }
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

/** The same layout without glass: a tinted capsule and a tinted pill behind the selected tab. */
@Composable
private fun PlainNavBar(tabs: List<AppTab>, selected: AppTab, onSelect: (AppTab) -> Unit, modifier: Modifier) {
    val colors = MaterialTheme.colorScheme
    Row(
        modifier
            .height(liquidBottomBarHeight())
            .clip(CircleShape)
            .background(colors.surfaceContainerHigh.copy(alpha = 0.96f))
            .border(0.6.dp, colors.outlineVariant.copy(alpha = 0.45f), CircleShape)
            .padding(4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        tabs.forEach { tab ->
            val isSelected = tab == selected
            Box(
                Modifier
                    .weight(1f)
                    .clip(CircleShape)
                    .background(if (isSelected) colors.onSurface.copy(alpha = 0.08f) else Color.Transparent)
                    .selectable(isSelected, role = Role.Tab) { onSelect(tab) }
                    .padding(vertical = 6.dp),
                contentAlignment = Alignment.Center,
            ) {
                Column(
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(2.dp),
                ) { TabContent(tab, isSelected) }
            }
        }
    }
}

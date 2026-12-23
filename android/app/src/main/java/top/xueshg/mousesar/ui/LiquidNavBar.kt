package top.xueshg.mousesar.ui

import android.os.Build
import androidx.annotation.DrawableRes
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.text.BasicText
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ColorProducer
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.kyant.backdrop.Backdrop
import top.xueshg.mousesar.R
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.shell.hasLiquidGlass
import top.xueshg.mousesar.ui.liquid.LiquidTabs
import top.xueshg.mousesar.ui.liquid.LocalLiquidTabAccent

/** The tab's icon: an outline, filled in while its page is the one showing. */
@DrawableRes
private fun AppTab.icon(selected: Boolean): Int = when (this) {
    AppTab.Home -> if (selected) R.drawable.ic_tab_home_filled else R.drawable.ic_tab_home
    AppTab.Touchpad -> if (selected) R.drawable.ic_tab_touchpad_filled else R.drawable.ic_tab_touchpad
    AppTab.Keyboard -> if (selected) R.drawable.ic_tab_keyboard_filled else R.drawable.ic_tab_keyboard
    AppTab.Cast -> if (selected) R.drawable.ic_tab_cast_filled else R.drawable.ic_tab_cast
    AppTab.Settings -> if (selected) R.drawable.ic_tab_settings_filled else R.drawable.ic_tab_settings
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
 * It lies along the bottom, or with [vertical] stands at the side. [backdrop] must be opaque: where it is not, what lies
 * behind the bar shows through the glass a second time, sharp and in its own place.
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
    val view = LocalView.current
    val currentTabs by rememberUpdatedState(tabs)
    val currentSelected by rememberUpdatedState(selected)
    // A different number of tabs, or the other direction, is a different bar: start its animations afresh.
    key(tabs.size, vertical) {
        LiquidTabs(
            selectedTabIndex = { currentTabs.indexOf(currentSelected).coerceAtLeast(0) },
            onTabSelected = { index ->
                currentTabs.getOrNull(index)?.let { tab ->
                    if (tab != currentSelected) view.buzz()
                    onSelect(tab)
                }
            },
            backdrop = backdrop.takeIf { LocalLiquidGlass.current && AppSettings.get(view.context).liquidGlass },
            tabLabels = tabs.map { it.label },
            vertical = vertical,
            modifier = if (vertical) {
                modifier.heightIn(max = 76.dp * tabs.size).fillMaxHeight()
            } else {
                modifier.widthIn(max = 440.dp).fillMaxWidth(if (tabs.size > 3 || LocalDensity.current.fontScale > 1.3f) 1f else 0.8f)
            },
        ) { index -> TabContent(index, tabs[index], tabs[index] == selected) }
    }
}

@Composable
private fun TabContent(index: Int, tab: AppTab, selected: Boolean) {
    val (plain, accent) = MaterialTheme.colorScheme.run { onSurfaceVariant to primary }
    val share by rememberUpdatedState(LocalLiquidTabAccent.current)
    val color = ColorProducer { lerp(plain, accent, share(index)) }
    val icon = tab.icon(selected)
    // Icon goes on drawing the first picture it got as long as [color] is the same one.
    key(icon) { Icon(painterResource(icon), tint = color, contentDescription = null, modifier = Modifier.size(24.dp)) }
    BasicText(
        tab.label,
        color = color,
        style = MaterialTheme.typography.labelSmall.copy(textAlign = TextAlign.Center),
        maxLines = 1,
        overflow = TextOverflow.Ellipsis,
    )
}

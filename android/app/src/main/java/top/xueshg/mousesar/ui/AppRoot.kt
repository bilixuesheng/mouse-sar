package top.xueshg.mousesar.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.calculateEndPadding
import androidx.compose.foundation.layout.calculateStartPadding
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.systemBars
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.max
import com.kyant.backdrop.backdrops.layerBackdrop
import com.kyant.backdrop.backdrops.rememberLayerBackdrop
import top.xueshg.mousesar.TouchpadScreen
import top.xueshg.mousesar.cast.CastScreen
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.home.HomePage
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.settings.SettingsPage
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.shell.visibleTabs
import top.xueshg.mousesar.ui.liquid.liquidBarThickness

/** Space between the bar and the edge of the window it sits at (clear of the system bars and any cutout). */
private val BarMargin = 10.dp

/**
 * The app frame: the current tab's page fills the window and the liquid glass tab bar floats over its bottom, or with
 * the phone sideways over its left side. Connected, the bar offers 触控板 / 键盘 / 投屏 / 设置; otherwise 主页 / 设置.
 * Connecting jumps to 触控板, disconnecting back to 主页.
 */
@Composable
fun AppRoot(openFloating: () -> Unit) {
    val state by ConnectionManager.state.collectAsState()
    val connected = state is ConnectionManager.State.Connected || state is ConnectionManager.State.Reconnecting
    val tabs = visibleTabs(connected)
    var chosen by rememberSaveable { mutableStateOf(AppTab.Home) }
    var wasConnected by rememberSaveable { mutableStateOf(connected) }
    // Picked here and not only in the effect below, so a page that just went away never shows for a frame.
    val tab = if (chosen in tabs) chosen else tabs.first()
    LaunchedEffect(connected) {
        chosen = if (wasConnected && !connected) AppTab.Home else tab
        wasConnected = connected
    }
    val configuration = LocalConfiguration.current
    val sideways = configuration.screenWidthDp > configuration.screenHeightDp

    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface)) {
        val padding = pagePadding(sideways)
        val backdrop = rememberLayerBackdrop()

        if (tab == AppTab.Cast) {
            // The video stays out of the glass's backdrop: a TextureView recorded into another layer may not update.
            if (sideways) {
                // The picture starts beside the bar, which would otherwise cover the PC's desktop.
                val start = padding.calculateStartPadding(LocalLayoutDirection.current)
                Box(Modifier.fillMaxSize().background(Color.Black).padding(start = start)) {
                    CastScreen(PaddingValues(top = padding.calculateTopPadding(), bottom = padding.calculateBottomPadding()))
                }
            } else {
                CastScreen(padding)
            }
        } else {
            Box(Modifier.fillMaxSize().layerBackdrop(backdrop)) {
                when (tab) {
                    AppTab.Home -> HomePage(padding)
                    AppTab.Touchpad -> TouchpadScreen(
                        onMessages = ConnectionManager::send,
                        modifier = Modifier.fillMaxSize().padding(padding).padding(horizontal = 14.dp, vertical = 8.dp),
                    )
                    AppTab.Keyboard -> KeyboardScreen(
                        onMessages = ConnectionManager::send,
                        modifier = Modifier.fillMaxSize().padding(padding).padding(horizontal = 14.dp, vertical = 8.dp),
                        fullKeyboard = sideways,
                    )
                    AppTab.Settings -> SettingsPage(padding, openFloating)
                    AppTab.Cast -> Unit
                }
            }
        }

        LiquidNavBar(
            backdrop = backdrop,
            tabs = tabs,
            selected = tab,
            onSelect = { chosen = it },
            vertical = sideways,
            // Never the input method's space: it covers the bar at the bottom rather than pushing it up into the page.
            modifier = if (sideways) {
                Modifier
                    .align(Alignment.CenterStart)
                    .windowInsetsPadding(WindowInsets.systemBars.union(WindowInsets.displayCutout))
                    .padding(start = BarMargin, top = 8.dp, bottom = 8.dp)
            } else {
                Modifier
                    .align(Alignment.BottomCenter)
                    .windowInsetsPadding(WindowInsets.systemBars.union(WindowInsets.displayCutout))
                    .padding(horizontal = 16.dp)
                    .padding(bottom = BarMargin)
            },
        )
    }
}

/**
 * System bars and cutout plus room for the bar, at the bottom or [sideways] at the left: its size, its margin and a
 * little air. An open input method covers the bar, so then the page ends right above it. Pages must not add the input
 * method's space again.
 */
@Composable
private fun pagePadding(sideways: Boolean): PaddingValues {
    val insets = WindowInsets.systemBars.union(WindowInsets.displayCutout).asPaddingValues()
    val inputMethod = WindowInsets.ime.asPaddingValues().calculateBottomPadding()
    val direction = LocalLayoutDirection.current
    val bar = liquidBarThickness(vertical = sideways) + BarMargin
    return PaddingValues(
        start = insets.calculateStartPadding(direction) + if (sideways) bar + 8.dp else 0.dp,
        top = insets.calculateTopPadding(),
        end = insets.calculateEndPadding(direction),
        bottom = max(insets.calculateBottomPadding() + if (sideways) 0.dp else bar + 14.dp, inputMethod),
    )
}

package top.xueshg.mousesar.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.calculateEndPadding
import androidx.compose.foundation.layout.calculateStartPadding
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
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
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.dp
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
import top.xueshg.mousesar.ui.liquid.liquidBottomBarHeight

/** Space between the bar and the window's bottom edge (above the system navigation). */
private val BarMargin = 10.dp

/**
 * The app frame: the current tab's page fills the window and the liquid glass tab bar floats over its bottom.
 * Connected, the bar offers 触控板 / 键盘 / 投屏 / 设置; otherwise 主页 / 设置. Connecting
 * jumps to 触控板, disconnecting back to 主页. 投屏 in landscape has the screen to itself.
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
    // Sideways the PC's picture fills the screen and the bar would lie on its taskbar: the page has its own way out.
    val fullScreen = tab == AppTab.Cast && configuration.screenWidthDp > configuration.screenHeightDp

    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface)) {
        val padding = pagePadding(bar = !fullScreen)
        val backdrop = rememberLayerBackdrop()

        if (tab == AppTab.Cast) {
            // The video stays out of the glass's backdrop: a TextureView recorded into another layer may not update.
            CastScreen(padding, onLeave = if (fullScreen) ({ chosen = AppTab.Touchpad }) else null)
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
                        modifier = Modifier.fillMaxSize().padding(padding).imePadding().padding(horizontal = 14.dp, vertical = 8.dp),
                    )
                    AppTab.Settings -> SettingsPage(padding, openFloating)
                    AppTab.Cast -> Unit
                }
            }
        }

        if (!fullScreen) LiquidNavBar(
            backdrop = backdrop,
            tabs = tabs,
            selected = tab,
            onSelect = { chosen = it },
            modifier = Modifier
                .align(Alignment.BottomCenter)
                .windowInsetsPadding(WindowInsets.safeDrawing)
                .padding(horizontal = 16.dp)
                .padding(bottom = BarMargin),
        )
    }
}

/** Safe-drawing insets plus, with the [bar] showing, room for it (its height, its margin and a little air above it). */
@Composable
private fun pagePadding(bar: Boolean): PaddingValues {
    val insets = WindowInsets.safeDrawing.asPaddingValues()
    val direction = LocalLayoutDirection.current
    return PaddingValues(
        start = insets.calculateStartPadding(direction),
        top = insets.calculateTopPadding(),
        end = insets.calculateEndPadding(direction),
        bottom = insets.calculateBottomPadding() + if (bar) liquidBottomBarHeight() + BarMargin + 14.dp else 0.dp,
    )
}

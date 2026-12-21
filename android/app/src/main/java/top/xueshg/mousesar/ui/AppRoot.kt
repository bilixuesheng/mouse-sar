package top.xueshg.mousesar.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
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
import top.xueshg.mousesar.shell.NavBarPlacement
import top.xueshg.mousesar.shell.navBarPlacement
import top.xueshg.mousesar.shell.visibleTabs

/** Room the floating bar takes (its thickness plus margins), so pages keep their content clear of it. */
private val BarReserve = 92.dp

/**
 * The app frame: the current tab's page fills the window and a glass capsule bar floats over it (bottom in portrait,
 * left in landscape). Connected, the bar offers 主页 / 触控板 / 键盘 / 投屏 / 设置; otherwise 主页 / 设置. Connecting
 * from 主页 jumps to 触控板.
 */
@Composable
fun AppRoot(openFloating: () -> Unit) {
    val state by ConnectionManager.state.collectAsState()
    val connected = state is ConnectionManager.State.Connected || state is ConnectionManager.State.Reconnecting
    val tabs = visibleTabs(connected)
    var tab by rememberSaveable { mutableStateOf(AppTab.Home) }
    var wasConnected by rememberSaveable { mutableStateOf(connected) }
    LaunchedEffect(connected) {
        if (connected && !wasConnected && tab == AppTab.Home) tab = AppTab.Touchpad
        if (!connected && tab !in visibleTabs(false)) tab = AppTab.Home
        wasConnected = connected
    }

    BoxWithConstraints(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface)) {
        val placement = navBarPlacement(constraints.maxWidth, constraints.maxHeight)
        val padding = pagePadding(placement)
        val backdrop = rememberLayerBackdrop()

        if (tab == AppTab.Cast) {
            // The video stays out of the glass's backdrop: a TextureView recorded into another layer may not update.
            CastScreen(padding)
        } else {
            Box(Modifier.fillMaxSize().layerBackdrop(backdrop)) {
                when (tab) {
                    AppTab.Home -> HomePage(padding, openFloating)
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

        val bottom = placement == NavBarPlacement.Bottom
        GlassNavBar(
            backdrop = backdrop,
            tabs = tabs,
            selected = tab,
            onSelect = { tab = it },
            vertical = !bottom,
            modifier = Modifier
                .align(if (bottom) Alignment.BottomCenter else Alignment.CenterStart)
                .windowInsetsPadding(WindowInsets.safeDrawing)
                .padding(if (bottom) 14.dp else 12.dp),
        )
    }
}

/** Safe-drawing insets plus room for the bar on its side. */
@Composable
private fun pagePadding(placement: NavBarPlacement): PaddingValues {
    val insets = WindowInsets.safeDrawing.asPaddingValues()
    val direction = LocalLayoutDirection.current
    return PaddingValues(
        start = insets.calculateStartPadding(direction) + if (placement == NavBarPlacement.Start) BarReserve else 0.dp,
        top = insets.calculateTopPadding(),
        end = insets.calculateEndPadding(direction),
        bottom = insets.calculateBottomPadding() + if (placement == NavBarPlacement.Bottom) BarReserve else 0.dp,
    )
}

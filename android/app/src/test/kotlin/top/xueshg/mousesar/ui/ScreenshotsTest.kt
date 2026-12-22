package top.xueshg.mousesar.ui

import androidx.activity.compose.LocalActivityResultRegistryOwner
import androidx.activity.result.ActivityResultRegistry
import androidx.activity.result.ActivityResultRegistryOwner
import androidx.activity.result.contract.ActivityResultContract
import androidx.compose.foundation.background
import androidx.core.app.ActivityOptionsCompat
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import app.cash.paparazzi.DeviceConfig
import app.cash.paparazzi.Paparazzi
import com.android.resources.ScreenOrientation
import com.kyant.backdrop.backdrops.rememberLayerBackdrop
import org.junit.Rule
import org.junit.Test
import top.xueshg.mousesar.TouchpadScreen
import top.xueshg.mousesar.PopupComposePage
import top.xueshg.mousesar.home.HomePage
import top.xueshg.mousesar.home.PairPage
import top.xueshg.mousesar.home.PairTarget
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.overlay.Ball
import top.xueshg.mousesar.settings.ConnectionSettings
import top.xueshg.mousesar.settings.CursorSettings
import top.xueshg.mousesar.settings.SettingsPage
import top.xueshg.mousesar.settings.TouchpadSettings
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.shell.visibleTabs

/**
 * Renders the main pages on the JVM (Paparazzi) to look at the layout without a phone. Run
 * `./gradlew :app:recordPaparazziDebug`; images land in app/src/test/snapshots.
 */
class ScreenshotsTest {
    @get:Rule
    val paparazzi = Paparazzi(deviceConfig = DeviceConfig.PIXEL_6, maxPercentDifference = 100.0)

    private val page = PaddingValues(top = 32.dp, bottom = 110.dp)

    @Composable
    private fun Registry(content: @Composable () -> Unit) {
        val registry = object : ActivityResultRegistryOwner {
            override val activityResultRegistry = object : ActivityResultRegistry() {
                override fun <I, O> onLaunch(requestCode: Int, contract: ActivityResultContract<I, O>, input: I, options: ActivityOptionsCompat?) = Unit
            }
        }
        CompositionLocalProvider(LocalLiquidGlass provides false, LocalActivityResultRegistryOwner provides registry, content = content)
    }

    @Composable
    private fun Frame(tab: AppTab, tabs: List<AppTab>, sideways: Boolean = false, content: @Composable () -> Unit) {
        Registry {
            MouseSarTheme {
                Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface)) {
                    content()
                    LiquidNavBar(
                        rememberLayerBackdrop(), tabs, tab, {},
                        if (sideways) Modifier.align(Alignment.CenterStart).padding(start = 40.dp, top = 24.dp, bottom = 24.dp)
                        else Modifier.align(Alignment.BottomCenter).padding(horizontal = 16.dp).padding(bottom = 28.dp),
                        vertical = sideways,
                    )
                }
            }
        }
    }

    @Composable
    private fun Page(content: @Composable () -> Unit) = Registry { MouseSarTheme(content = content) }

    @Test
    fun home() = paparazzi.snapshot { Frame(AppTab.Home, listOf(AppTab.Home, AppTab.Settings)) { HomePage(page) {} } }

    @Test
    fun settings() = paparazzi.snapshot { Frame(AppTab.Settings, visibleTabs(connected = true)) { SettingsPage(page, {}) {} } }

    @Test
    fun touchpadSettings() = paparazzi.snapshot { Page { TouchpadSettings {} } }

    @Test
    fun cursorSettings() = paparazzi.snapshot { Page { CursorSettings {} } }

    @Test
    fun connectionSettings() = paparazzi.snapshot { Page { ConnectionSettings {} } }

    @Test
    fun pairing() = paparazzi.snapshot { Page { PairPage(PairTarget()) {} } }

    @Test
    fun popup() = paparazzi.snapshot { Page { PopupComposePage({}) {} } }

    /** The collapsed 悬浮窗, smallest to largest, on light and dark. */
    @Test
    fun ball() = paparazzi.snapshot {
        MouseSarTheme {
            Column {
                for (colour in listOf(Color(0xFFECEFF4), Color(0xFF202228))) {
                    Row(Modifier.weight(1f).fillMaxWidth().background(colour), Arrangement.SpaceEvenly, Alignment.CenterVertically) {
                        for (size in listOf(40, 56, 88)) Box(Modifier.size(size.dp)) { Ball({ _, _ -> }, {}, {}) }
                    }
                }
            }
        }
    }

    /** The start of 开屏动画 (what the splash screen shows too), the click, and the app opening. */
    @Test
    fun opening() = paparazzi.snapshot {
        MouseSarTheme {
            Row(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.primary)) {
                for (time in listOf(0f, 0.27f, 0.4f, 0.55f)) Box(Modifier.weight(1f)) { OpeningFrame({ time }, Color(0xFFEFF2FF)) }
            }
        }
    }

    @Test
    fun touchpadSideways() {
        paparazzi.unsafeUpdateConfig(DeviceConfig.PIXEL_6.copy(orientation = ScreenOrientation.LANDSCAPE))
        paparazzi.snapshot {
            Frame(AppTab.Keyboard, visibleTabs(connected = true), sideways = true) {
                TouchpadScreen({}, Modifier.fillMaxSize().padding(start = 118.dp, top = 24.dp, bottom = 24.dp, end = 14.dp))
            }
        }
    }

    @Test
    fun touchpad() = paparazzi.snapshot {
        Frame(AppTab.Touchpad, visibleTabs(connected = true)) {
            TouchpadScreen({}, Modifier.fillMaxSize().padding(page).padding(horizontal = 14.dp, vertical = 8.dp))
        }
    }

    /** With the input method open, everything has to fit into the upper half of the screen. */
    @Test
    fun keyboardWithInputMethodOpen() = paparazzi.snapshot {
        Frame(AppTab.Keyboard, visibleTabs(connected = true)) {
            KeyboardScreen(
                {}, Modifier.fillMaxSize().padding(top = 32.dp, bottom = 380.dp).padding(horizontal = 14.dp, vertical = 8.dp),
                fullKeyboard = false,
            )
        }
    }
}

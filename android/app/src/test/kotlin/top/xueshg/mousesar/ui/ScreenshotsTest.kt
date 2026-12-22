package top.xueshg.mousesar.ui

import androidx.activity.compose.LocalActivityResultRegistryOwner
import androidx.activity.result.ActivityResultRegistry
import androidx.activity.result.ActivityResultRegistryOwner
import androidx.activity.result.contract.ActivityResultContract
import androidx.compose.foundation.background
import androidx.core.app.ActivityOptionsCompat
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import app.cash.paparazzi.DeviceConfig
import app.cash.paparazzi.Paparazzi
import com.android.resources.ScreenOrientation
import com.kyant.backdrop.backdrops.rememberLayerBackdrop
import org.junit.Rule
import org.junit.Test
import top.xueshg.mousesar.TouchpadScreen
import top.xueshg.mousesar.home.HomePage
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.settings.SettingsPage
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
    private fun Frame(tab: AppTab, tabs: List<AppTab>, sideways: Boolean = false, content: @Composable () -> Unit) {
        val registry = object : ActivityResultRegistryOwner {
            override val activityResultRegistry = object : ActivityResultRegistry() {
                override fun <I, O> onLaunch(requestCode: Int, contract: ActivityResultContract<I, O>, input: I, options: ActivityOptionsCompat?) = Unit
            }
        }
        CompositionLocalProvider(LocalLiquidGlass provides false, LocalActivityResultRegistryOwner provides registry) {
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

    @Test
    fun home() = paparazzi.snapshot { Frame(AppTab.Home, listOf(AppTab.Home, AppTab.Settings)) { HomePage(page) } }

    @Test
    fun settings() = paparazzi.snapshot { Frame(AppTab.Settings, visibleTabs(connected = true)) { SettingsPage(page) {} } }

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

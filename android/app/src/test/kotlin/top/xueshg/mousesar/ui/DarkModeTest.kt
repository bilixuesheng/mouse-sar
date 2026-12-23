package top.xueshg.mousesar.ui

import android.app.Application
import android.app.UiModeManager
import android.content.pm.ActivityInfo
import android.view.Window
import androidx.activity.ComponentActivity
import androidx.activity.compose.LocalActivity
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.core.view.WindowCompat
import androidx.test.core.app.ApplicationProvider
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.rules.ExternalResource
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import top.xueshg.mousesar.settings.AppSettings

/** The dark look, chosen in 外观 while the system itself is light. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34], qualifiers = "w400dp-h800dp-port-notnight")
class DarkModeTest {
    private val app = ApplicationProvider.getApplicationContext<Application>()

    @get:Rule(order = 0)
    val host = object : ExternalResource() {
        override fun before() {
            shadowOf(app.packageManager).addOrUpdateActivity(ActivityInfo().apply {
                name = ComponentActivity::class.java.name
                packageName = app.packageName
            })
        }
    }

    @get:Rule(order = 1)
    val compose = createComposeRule()

    @Test
    fun `the system hears which look was chosen, for the splash screen`() {
        val settings = AppSettings.get(app)
        val system = shadowOf(app.getSystemService(UiModeManager::class.java))
        settings.themeMode = AppSettings.THEME_DARK
        compose.setContent { TellSystemTheme(settings) }
        compose.waitForIdle()
        assertEquals(UiModeManager.MODE_NIGHT_YES, system.applicationNightMode)
        settings.themeMode = AppSettings.THEME_LIGHT
        compose.waitForIdle()
        assertEquals(UiModeManager.MODE_NIGHT_NO, system.applicationNightMode)
        settings.themeMode = AppSettings.THEME_SYSTEM
        compose.waitForIdle()
        assertEquals(UiModeManager.MODE_NIGHT_AUTO, system.applicationNightMode)
    }

    /** Android 9 paints behind its three buttons: white buttons on white are gone. */
    @Test
    @Config(sdk = [28])
    fun `the system's buttons can be seen on Android 9, dark or light`() {
        var dark by mutableStateOf(true)
        lateinit var window: Window
        compose.setContent {
            window = LocalActivity.current!!.window
            MouseSarTheme(dark) { SystemBars(dark) }
        }
        for (look in listOf(true, false, true)) {
            dark = look
            compose.waitForIdle()
            assertEquals(!look, WindowCompat.getInsetsController(window, window.decorView).isAppearanceLightNavigationBars)
            @Suppress("DEPRECATION")
            assertEquals(!look, Color(window.navigationBarColor).copy(alpha = 1f).luminance() > 0.5f)
        }
    }
}

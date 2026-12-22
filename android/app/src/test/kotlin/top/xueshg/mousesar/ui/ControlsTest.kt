package top.xueshg.mousesar.ui

import android.app.Application
import android.content.pm.ActivityInfo
import android.os.VibrationAttributes
import android.os.Vibrator
import androidx.activity.ComponentActivity
import androidx.compose.foundation.layout.size
import androidx.compose.material3.LocalContentColor
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertTextContains
import androidx.compose.ui.test.hasSetTextAction
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performTextInput
import androidx.compose.ui.test.performTouchInput
import androidx.compose.ui.unit.dp
import androidx.test.core.app.ApplicationProvider
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.ExternalResource
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowSettings
import top.xueshg.mousesar.MainActivity
import top.xueshg.mousesar.TouchpadScreen
import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.ButtonUp
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.MouseButton
import top.xueshg.mousesar.core.protocol.TextInput
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.overlay.FloatingWindowService
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.shell.AppTab

/** Touches the real screens. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34], qualifiers = "w400dp-h800dp-port")
class ControlsTest {
    private val app = ApplicationProvider.getApplicationContext<Application>()

    /** The empty activity the screens are shown in, made known here so that it is not in the app's own manifest. */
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

    private val sent = mutableListOf<Message>()

    @Test
    fun `text that was not sent is still there on coming back to the page`() {
        var page by mutableStateOf(true)
        compose.setContent { MouseSarTheme { if (page) KeyboardScreen({ sent += it }, Modifier.size(400.dp, 600.dp)) } }
        compose.onNode(hasSetTextAction()).performTextInput("还没发")
        page = false
        compose.waitForIdle()
        compose.onNodeWithText("还没发").assertDoesNotExist()
        page = true
        compose.onNode(hasSetTextAction()).assertTextContains("还没发")

        compose.onNodeWithContentDescription("发送").performClick()
        assertEquals(listOf<Message>(TextInput("还没发")), sent)
        page = false
        compose.waitForIdle()
        page = true
        compose.onNodeWithText("还没发").assertDoesNotExist()
    }

    @Test
    fun `mouse buttons shrink and vibrate while pressed`() {
        compose.setContent { MouseSarTheme { TouchpadScreen({ sent += it }, Modifier.size(400.dp, 600.dp)) } }
        pressAndCheck("左键")
        assertEquals(listOf(ButtonDown(MouseButton.Left), ButtonUp(MouseButton.Left)), sent)
    }

    @Test
    fun `keys shrink and vibrate while pressed`() {
        compose.setContent { MouseSarTheme { KeyboardScreen({ sent += it }, Modifier.size(400.dp, 600.dp)) } }
        pressAndCheck("Esc")
        assertEquals(2, sent.size)
    }

    @Test
    fun `texts that name no colour can be read in the light and in the dark`() {
        var dark by mutableStateOf(false)
        var brightness = 0f
        compose.setContent { MouseSarTheme(dark) { brightness = LocalContentColor.current.luminance() } }
        compose.runOnIdle { assertTrue(brightness < 0.2f) }
        dark = true
        compose.runOnIdle { assertTrue(brightness > 0.6f) }
    }

    private fun pressAndCheck(label: String) {
        val key = compose.onNodeWithText(label)
        fun width() = key.fetchSemanticsNode().boundsInRoot.width
        val full = width()
        key.performTouchInput { down(center) }
        compose.waitForIdle()
        assertEquals("it shrinks", 0.9f, width() / full, 0.03f)
        val vibrator = shadowOf(app.getSystemService(Vibrator::class.java))
        assertEquals("it vibrates", VibrationAttributes.USAGE_PHYSICAL_EMULATION, (vibrator.vibrationAttributesFromLastVibration as VibrationAttributes?)?.usage)
        key.performTouchInput { up() }
        compose.waitForIdle()
        assertEquals("it springs back", 1f, width() / full, 0.03f)
    }

    @Test
    fun `the floating window hands over to the app and closes`() {
        ShadowSettings.setCanDrawOverlays(true)
        AppSettings.get(app).floatingKeyboard = true
        compose.setContent {}
        val service = Robolectric.buildService(FloatingWindowService::class.java).create()
        compose.onNodeWithContentDescription("回到 Mouse SAR 并关闭悬浮窗").performClick()
        val started = shadowOf(app).nextStartedActivity
        assertEquals(MainActivity::class.java.name, started.component?.className)
        assertEquals(AppTab.Keyboard.name, started.getStringExtra(MainActivity.EXTRA_TAB))
        assertEquals(FloatingWindowService::class.java.name, shadowOf(app).nextStoppedService?.component?.className)
        service.destroy()
    }

    @Test
    fun `the app opens on the page it is asked for`() {
        var opened = false
        compose.setContent { MouseSarTheme { AppRoot({}, openTab = AppTab.Settings, onTabOpened = { opened = true }) } }
        compose.onNodeWithText("触控板与键盘").assertIsDisplayed()
        assertTrue(opened)
    }
}

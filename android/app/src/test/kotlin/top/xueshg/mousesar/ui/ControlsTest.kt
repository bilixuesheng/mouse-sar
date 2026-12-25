package top.xueshg.mousesar.ui

import android.app.Application
import android.content.pm.ActivityInfo
import android.graphics.Canvas
import android.os.VibrationAttributes
import android.os.Vibrator
import android.view.View
import androidx.activity.ComponentActivity
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.SemanticsNodeInteraction
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsFocused
import androidx.compose.ui.test.assertIsNotDisplayed
import androidx.compose.ui.test.assertIsNotFocused
import androidx.compose.ui.test.assertIsOn
import androidx.compose.ui.test.assertTextContains
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasSetTextAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.moveBy
import androidx.compose.ui.test.onAllNodesWithTag
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.onRoot
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performTextInput
import androidx.compose.ui.test.performTouchInput
import androidx.compose.ui.unit.dp
import androidx.core.graphics.createBitmap
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.test.core.app.ApplicationProvider
import com.kyant.backdrop.backdrops.rememberLayerBackdrop
import kotlin.math.roundToInt
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.ExternalResource
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowSettings
import org.robolectric.util.ReflectionHelpers
import top.xueshg.mousesar.MainActivity
import top.xueshg.mousesar.TouchpadArea
import top.xueshg.mousesar.TouchpadScreen
import top.xueshg.mousesar.connection.PairedPc
import top.xueshg.mousesar.connection.PairedPcs
import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.ButtonUp
import top.xueshg.mousesar.core.protocol.KeyDown
import top.xueshg.mousesar.core.protocol.KeyUp
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.MouseButton
import top.xueshg.mousesar.core.protocol.MovedAt
import top.xueshg.mousesar.core.protocol.RelativeMove
import top.xueshg.mousesar.core.protocol.TextInput
import top.xueshg.mousesar.home.HomePage
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.overlay.FloatingWindowService
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.shell.visibleTabs
import top.xueshg.mousesar.update.UpdateRow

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

    /** Otherwise Android keeps them back until the phone's own screen has its next picture. */
    @Test
    fun `touches on the touchpad come at once, also when the first finger is on a button`() {
        lateinit var view: View
        compose.setContent {
            view = LocalView.current
            TouchpadScreen({ sent += it }, Modifier.size(400.dp, 600.dp).testTag("page"))
        }
        val attached = ReflectionHelpers.getField<Any>(view, "mAttachInfo")
        fun asked() = ReflectionHelpers.getField<Boolean>(attached, "mUnbufferedDispatchRequested")
        assertFalse(asked())
        compose.onNodeWithText("左键").performTouchInput { down(0, center) }
        assertFalse(asked())
        compose.onNodeWithTag("page").performTouchInput { down(1, center); moveBy(1, Offset(30f, 0f)) }
        assertTrue(asked())
    }

    @Test
    fun `keys shrink and vibrate while pressed`() {
        compose.setContent { MouseSarTheme { KeyboardScreen({ sent += it }, Modifier.size(400.dp, 600.dp)) } }
        pressAndCheck("Esc")
        assertEquals(2, sent.size)
    }

    @Test
    fun `a page is built once, and out of sight it is stopped, but the cast goes when it is left`() {
        var tab by mutableStateOf(AppTab.Touchpad)
        val tabs = visibleTabs(connected = true)
        val built = mutableListOf<AppTab>()
        val lives = mutableMapOf<AppTab, Lifecycle>()
        compose.setContent {
            TabPages(tab, tabs, vertical = false) { page ->
                remember { built += page }
                lives[page] = LocalLifecycleOwner.current.lifecycle
                Text(page.name)
            }
        }
        for (next in listOf(AppTab.Touchpad, AppTab.Settings, AppTab.Touchpad, AppTab.Cast, AppTab.Touchpad, AppTab.Cast)) {
            tab = next
            compose.waitForIdle()
            for (page in AppTab.entries) {
                if (page == next) compose.onNodeWithText(page.name).assertIsDisplayed() else compose.onNodeWithText(page.name).assertIsNotDisplayed()
                lives[page]?.let { assertEquals(page == next, it.currentState == Lifecycle.State.RESUMED) }
            }
        }
        assertEquals(listOf(AppTab.Touchpad, AppTab.Settings, AppTab.Cast, AppTab.Cast), built)
    }

    @Test
    fun `leaving a page lets go of what was held down on it`() {
        var tab by mutableStateOf(AppTab.Touchpad)
        val page = Modifier.size(400.dp, 600.dp)
        compose.setContent {
            MouseSarTheme {
                TabPages(tab, visibleTabs(connected = true), vertical = false) {
                    if (it == AppTab.Touchpad) TouchpadScreen({ sent += it }, page) else if (it == AppTab.Keyboard) KeyboardScreen({ sent += it }, page)
                }
            }
        }
        compose.onNodeWithText("左键").performTouchInput { down(center) }
        tab = AppTab.Keyboard
        compose.waitForIdle()
        assertEquals(listOf(ButtonDown(MouseButton.Left), ButtonUp(MouseButton.Left)), sent)
        compose.onRoot().performTouchInput { up() }

        assertEquals(2, sent.size)
        sent.clear()
        repeat(2) { compose.onNodeWithText("Ctrl").performClick() }
        compose.onNodeWithText("Esc").performClick()
        assertEquals(listOf(KeyDown::class, KeyDown::class, KeyUp::class), sent.map { it::class })
        compose.onNode(hasSetTextAction()).performClick().assertIsFocused()
        tab = AppTab.Settings
        compose.waitForIdle()
        assertEquals(KeyUp((sent.first() as KeyDown).key), sent.last())
        assertEquals(4, sent.size)
        tab = AppTab.Keyboard
        compose.onNode(hasSetTextAction()).assertIsNotFocused()
    }

    @Test
    fun `the bar of a download glides to where it has got, and gets there`() {
        var part by mutableStateOf<Float?>(null)
        var downloading by mutableStateOf(true)
        compose.setContent { MouseSarTheme { UpdateRow("正在下载", downloading, part) {} } }
        val bar = SemanticsMatcher.keyIsDefined(SemanticsProperties.ProgressBarRangeInfo)
        /** In hundredths, picture by picture, while there is a bar. */
        fun seen() = generateSequence {
            compose.mainClock.advanceTimeByFrame()
            compose.onAllNodes(bar).fetchSemanticsNodes().firstOrNull()?.let { (it.config[SemanticsProperties.ProgressBarRangeInfo].current * 100).roundToInt() }
        }.take(60).toList()
        part = 0.2f
        compose.waitForIdle()

        compose.mainClock.autoAdvance = false
        part = 0.5f
        val moving = seen()
        assertEquals(moving.sorted(), moving)
        assertEquals(listOf(20, 50), listOf(moving.first(), moving.last()))
        assertTrue("$moving", moving.distinct().size > 10)

        part = 1f
        downloading = false
        val leaving = seen()
        assertTrue("$leaving", leaving.size < 60 && leaving.last() >= 97)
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

    /** A row's small corners grow round, a button's round ones get small; both go back after. */
    @Test
    @GraphicsMode(GraphicsMode.Mode.NATIVE)
    fun `rows and buttons change their corners while pressed`() {
        val behind = Color.Magenta
        lateinit var screen: View
        compose.setContent {
            screen = LocalView.current
            MouseSarTheme {
                Column(Modifier.background(behind).width(300.dp)) {
                    SwitchRow("自然滚动", null, checked = false) {}
                    Button(onClick = {}, shapes = ButtonDefaults.shapes()) { Text("连接") }
                    ChoiceButtons(listOf(1 to "浅色", 2 to "深色"), 1) {}
                }
            }
        }
        // 4 dp in from the corner both ways is inside a corner of 4 or 8 dp and outside one of 20 or 28.
        fun cornerIsRound(node: SemanticsNodeInteraction): Boolean {
            val at = node.fetchSemanticsNode().boundsInRoot.topLeft + with(compose.density) { Offset(4.dp.toPx(), 4.dp.toPx()) }
            return compose.runOnIdle {
                val picture = createBitmap(screen.width, screen.height).also { screen.draw(Canvas(it)) }
                picture.getPixel(at.x.toInt(), at.y.toInt()) == behind.toArgb()
            }
        }
        fun check(node: SemanticsNodeInteraction, roundAtRest: Boolean) {
            assertEquals("at rest", roundAtRest, cornerIsRound(node))
            node.performTouchInput { down(center) }
            compose.mainClock.advanceTimeBy(1000) // a press counts after a moment, in case it becomes a scroll
            assertEquals("pressed", !roundAtRest, cornerIsRound(node))
            node.performTouchInput { up() }
            assertEquals("let go", roundAtRest, cornerIsRound(node))
        }
        check(compose.onNode(hasText("自然滚动") and hasClickAction()), roundAtRest = false)
        check(compose.onNode(hasText("连接") and hasClickAction()), roundAtRest = true)
        compose.onNodeWithText("浅色").assertIsOn()
        check(compose.onNodeWithText("深色"), roundAtRest = false)
    }

    @Test
    fun `a paired computer has its connect button and its menu side by side`() {
        val pc = PairedPc("aa", "书房电脑", "192.168.1.9", 47800)
        PairedPcs.get(app).save(pc)
        try {
            compose.setContent { MouseSarTheme { HomePage(PaddingValues()) {} } }
            val connect = compose.onNode(hasText("连接") and hasClickAction()).fetchSemanticsNode().boundsInRoot
            val menu = compose.onNodeWithContentDescription("更多").fetchSemanticsNode().boundsInRoot
            assertTrue("$connect is left of $menu", connect.width > 0 && connect.right <= menu.left)
        } finally {
            PairedPcs.get(app).remove(pc.fingerprint)
        }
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
    @Config(sdk = [28]) // the light in the bar is a shader from Android 13 on, and there is none for it here
    @GraphicsMode(GraphicsMode.Mode.NATIVE)
    fun `the tab the bubble is dragged off keeps the accent colour for as long as it is under it`() {
        lateinit var screen: View
        val tabs = AppTab.entries
        compose.setContent {
            screen = LocalView.current
            CompositionLocalProvider(LocalLiquidGlass provides false) {
                MaterialTheme(lightColorScheme(primary = Color.Blue, onSurfaceVariant = Color.Red)) {
                    Box(Modifier.fillMaxSize().background(Color.White)) {
                        LiquidNavBar(rememberLayerBackdrop(), tabs, tabs[0], {}, Modifier.testTag("bar"))
                    }
                }
            }
        }
        /** How many points of the first tab's icon and label are drawn in all of [colour]. */
        fun points(colour: Color): Int {
            compose.waitForIdle()
            val tab = compose.onNodeWithContentDescription(tabs[0].label).fetchSemanticsNode().boundsInRoot
            val picture = compose.runOnUiThread { createBitmap(screen.width, screen.height).also { screen.draw(Canvas(it)) } }
            return (tab.left.toInt()..<tab.right.toInt()).sumOf { x -> (tab.top.toInt()..<tab.bottom.toInt()).count { y -> Color(picture.getPixel(x, y)) == colour } }
        }
        val whole = points(Color.Blue)
        assertTrue("$whole", whole > 50)
        assertEquals(0, points(Color.Red))

        val first = compose.onNodeWithContentDescription(tabs[0].label)
        var at = 0f
        fun dragTo(tab: Float) {
            first.performTouchInput {
                if (at == 0f) down(center)
                // Slowly, so that it does not stretch.
                repeat(20) { moveBy(Offset(width * (tab - at) / 20, 0f), delayMillis = 50) }
            }
            at = tab
        }
        // Half of it has left, the other half is as blue as ever, and nothing is in between.
        dragTo(0.7f)
        val (blue, red) = points(Color.Blue) to points(Color.Red)
        assertTrue("$whole at first, then $blue blue and $red red", blue > whole / 5 && red > whole / 5)
        // All of it has left.
        dragTo(1f)
        assertEquals(0, points(Color.Blue))
        first.performTouchInput { up() }
    }

    @Test
    fun `the app opens on the page it is asked for`() {
        var opened = false
        compose.setContent { MouseSarTheme { AppRoot({}, openTab = AppTab.Settings, onTabOpened = { opened = true }) } }
        compose.onNodeWithText("触控板与键盘").assertIsDisplayed()
        assertTrue(opened)
    }

    @Test
    @GraphicsMode(GraphicsMode.Mode.NATIVE)
    fun `a page lies over the one it was opened from, both opening and going back`() {
        var page by mutableStateOf<SubPage?>(null)
        lateinit var screen: View
        compose.setContent {
            screen = LocalView.current
            Pages(page, Modifier.fillMaxSize().background(Color.White)) {
                Box(Modifier.fillMaxSize().testTag("${it ?: "tabs"}").background(if (it == SubPage.Touchpad) Color.Red else Color.Green))
            }
        }
        for (to in listOf(SubPage.Touchpad, null)) {
            compose.waitForIdle()
            compose.mainClock.autoAdvance = false
            page = to
            var between = 0
            repeat(40) {
                compose.mainClock.advanceTimeByFrame()
                val left = compose.onAllNodesWithTag("Touchpad").fetchSemanticsNodes().firstOrNull()?.positionInRoot?.x?.roundToInt() ?: return@repeat
                if (left !in 1..<screen.width - 1) return@repeat
                compose.runOnUiThread {
                    val picture = createBitmap(screen.width, screen.height).also { screen.draw(Canvas(it)) }
                    assertEquals("at its edge, on the way to ${to ?: "the tabs"}", Color.Red, Color(picture.getPixel(left + 1, screen.height / 2)))
                }
                between++
            }
            assertTrue("it was seen on the way ($between times)", between > 3)
            compose.mainClock.autoAdvance = true
        }
    }

    @Test
    @GraphicsMode(GraphicsMode.Mode.NATIVE)
    fun `a button that is on two pages is there all along on the one that opens`() {
        // As 弹窗消息, which is on the card in 设置 and on the 互传 page that opens from there.
        var page by mutableStateOf<SubPage?>(null)
        lateinit var screen: View
        compose.setContent {
            screen = LocalView.current
            Pages(page, Modifier.fillMaxSize().background(Color.White)) {
                if (it == null) Column(Modifier.fillMaxSize().background(Color.White)) {
                    Box(Modifier.sharedContainer("send").size(80.dp, 40.dp).background(Color.Gray))
                    Box(Modifier.sharedContainer("popup").size(80.dp, 40.dp).background(Color.Gray))
                } else Column(Modifier.sharedContainer("send", page = true).fillMaxSize().background(Color.White)) {
                    Spacer(Modifier.height(400.dp))
                    Box(Modifier.sharedContainer("popup").fillMaxWidth().height(80.dp).background(Color.Blue))
                }
            }
        }
        compose.waitForIdle()
        compose.mainClock.autoAdvance = false
        page = SubPage.Send
        val blue = (1..40).map {
            compose.mainClock.advanceTimeByFrame()
            compose.runOnIdle {
                val picture = createBitmap(screen.width, screen.height).also { screen.draw(Canvas(it)) }
                (0 until screen.height step 4).count { y -> Color(picture.getPixel(screen.width / 2, y)) == Color.Blue }
            }
        }
        // The page is solid after its first frames.
        assertTrue("blue on the way: $blue", blue.drop(8).all { it >= 5 })
    }

    @Test
    fun `a page opened from another grows out of its button there and goes back into it`() {
        var page by mutableStateOf<SubPage?>(SubPage.Send)
        var under by mutableStateOf<SubPage?>(null)
        compose.setContent {
            Pages(page, Modifier.fillMaxSize(), under) {
                if (it == SubPage.Popup) Box(Modifier.sharedContainer("popup", page = true).testTag("page").fillMaxSize())
                else Column(Modifier.fillMaxSize()) {
                    Spacer(Modifier.height(400.dp))
                    Box(Modifier.sharedContainer("popup").fillMaxWidth().height(80.dp))
                }
            }
        }
        val full = with(compose.density) { 800.dp.toPx() }
        fun heights() = (1..12).map {
            compose.mainClock.advanceTimeByFrame()
            compose.onAllNodesWithTag("page").fetchSemanticsNodes().firstOrNull()?.boundsInRoot?.height ?: 0f
        }
        compose.waitForIdle()
        compose.mainClock.autoAdvance = false
        under = SubPage.Send
        page = SubPage.Popup
        val opening = heights()
        assertTrue("growing: $opening", opening.any { it > 0 && it < full - 10 })
        compose.mainClock.advanceTimeBy(2_000)
        page = under
        under = null
        val closing = heights()
        assertTrue("shrinking: $closing", closing.any { it > 0 && it < full - 10 })
    }

    private val moved = mutableListOf<Message>()

    /** When each move was made, counted from the first. */
    private fun moveTimes() = moved.filterIsInstance<MovedAt>().map { it.millis }.let { all -> all.map { it - all.first() } }

    private fun showTouchpadArea(independent: Boolean) {
        AppSettings.get(app).independentCursor = independent
        compose.setContent { TouchpadArea({ moved += it }, Modifier.size(300.dp).testTag("pad")) }
    }

    @After
    fun `the cursor is the PC's again`() {
        AppSettings.get(app).independentCursor = false
    }

    @Test
    fun `each move of an independent cursor says first when the finger made it`() {
        showTouchpadArea(independent = true)

        compose.onNodeWithTag("pad").performTouchInput {
            down(center)
            moveBy(Offset(60f, 0f), delayMillis = 40)
            repeat(3) { moveBy(Offset(20f, 0f), delayMillis = 9) }
            up()
        }

        assertEquals(listOf(0L, 9L, 18L, 27L), moveTimes())
        val moves = moved.withIndex().filter { it.value is RelativeMove }
        assertEquals(4, moves.size)
        assertTrue(moves.all { moved[it.index - 1] is MovedAt })
    }

    @OptIn(ExperimentalTestApi::class)
    @Test
    fun `where the finger was while the phone was busy is told with the time it was there`() {
        showTouchpadArea(independent = true)

        compose.onNodeWithTag("pad").performTouchInput {
            down(center)
            moveBy(Offset(60f, 0f), delayMillis = 40)
            val at = center + Offset(60f, 0f)
            // The touchscreen looked every 8 ms, but all came at once.
            updatePointerTo(0, at + Offset(60f, 0f))
            moveWithHistory(listOf(-16L, -8L), listOf(at + Offset(20f, 0f), at + Offset(40f, 0f)), delayMillis = 24)
            up()
        }

        assertEquals(listOf(0L, 8L, 16L, 24L), moveTimes())
    }

    @Test
    fun `moves of the PC's own cursor go without a time, so that several waiting ones become one`() {
        showTouchpadArea(independent = false)

        compose.onNodeWithTag("pad").performTouchInput {
            down(center)
            repeat(4) { moveBy(Offset(40f, 0f), delayMillis = 9) }
            up()
        }

        assertTrue(moved.any { it is RelativeMove })
        assertTrue(moved.none { it is MovedAt })
    }
}

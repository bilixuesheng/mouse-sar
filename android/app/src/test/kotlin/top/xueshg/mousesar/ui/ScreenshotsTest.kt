package top.xueshg.mousesar.ui

import top.xueshg.mousesar.core.protocol.CursorStyle
import top.xueshg.mousesar.core.protocol.CursorAppearance
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.Brush
import androidx.compose.foundation.Canvas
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
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.unit.dp
import app.cash.paparazzi.DeviceConfig
import app.cash.paparazzi.Paparazzi
import com.android.resources.ScreenOrientation
import com.kyant.backdrop.backdrops.layerBackdrop
import com.kyant.backdrop.backdrops.rememberLayerBackdrop
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import top.xueshg.mousesar.TouchpadScreen
import top.xueshg.mousesar.PopupComposePage
import top.xueshg.mousesar.cast.CastScreen
import top.xueshg.mousesar.cast.CastTargetList
import top.xueshg.mousesar.cast.FoldedWindowBar
import top.xueshg.mousesar.cast.WindowBar
import top.xueshg.mousesar.connection.PairedPc
import top.xueshg.mousesar.core.protocol.DisplayInfo
import top.xueshg.mousesar.core.protocol.PcEntry
import top.xueshg.mousesar.core.protocol.PcEntryKind
import top.xueshg.mousesar.core.protocol.WindowCondition
import top.xueshg.mousesar.core.protocol.WindowInfo
import top.xueshg.mousesar.home.HomePage
import top.xueshg.mousesar.home.PairPage
import top.xueshg.mousesar.home.PairTarget
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.overlay.Ball
import top.xueshg.mousesar.overlay.FloatingWindow
import top.xueshg.mousesar.overlay.WindowRect
import top.xueshg.mousesar.settings.ConnectionSettings
import top.xueshg.mousesar.settings.CursorSettings
import top.xueshg.mousesar.settings.SettingsPage
import top.xueshg.mousesar.settings.TouchpadSettings
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.shell.BarGlass
import top.xueshg.mousesar.shell.CursorMode
import top.xueshg.mousesar.shell.visibleTabs
import top.xueshg.mousesar.transfer.BrowseFolders
import top.xueshg.mousesar.transfer.Crumb
import top.xueshg.mousesar.transfer.FolderRows
import top.xueshg.mousesar.transfer.PickedBar
import top.xueshg.mousesar.transfer.SendPage
import top.xueshg.mousesar.transfer.Transfer
import top.xueshg.mousesar.transfer.TransferRow
import top.xueshg.mousesar.transfer.TransferState
import top.xueshg.mousesar.update.UpdateRow

/**
 * Renders the main pages on the JVM (Paparazzi) to look at the layout without a phone. Run
 * `./gradlew :app:recordPaparazziDebug`; images land in app/src/test/snapshots.
 */
class ScreenshotsTest {
    @get:Rule
    val paparazzi = Paparazzi(deviceConfig = DeviceConfig.PIXEL_6, maxPercentDifference = 100.0)

    private val page = PaddingValues(top = 32.dp, bottom = 110.dp)

    @Composable
    private fun Registry(glass: BarGlass = BarGlass.None, content: @Composable () -> Unit) {
        val registry = object : ActivityResultRegistryOwner {
            override val activityResultRegistry = object : ActivityResultRegistry() {
                override fun <I, O> onLaunch(requestCode: Int, contract: ActivityResultContract<I, O>, input: I, options: ActivityOptionsCompat?) = Unit
            }
        }
        CompositionLocalProvider(LocalBarGlass provides glass, LocalActivityResultRegistryOwner provides registry, content = content)
    }

    @Composable
    private fun Frame(tab: AppTab, tabs: List<AppTab>, sideways: Boolean = false, dark: Boolean = false, content: @Composable () -> Unit) {
        Registry {
            MouseSarTheme(dark) {
                Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface)) {
                    content()
                    LiquidNavBar(
                        rememberLayerBackdrop(), tabs, tab, {},
                        if (sideways) Modifier.align(Alignment.CenterStart).padding(start = 40.dp, top = 24.dp, bottom = 24.dp)
                        else Modifier.align(Alignment.BottomCenter).padding(horizontal = 24.dp).padding(bottom = 28.dp),
                        vertical = sideways,
                    )
                }
            }
        }
    }

    @Composable
    private fun Page(dark: Boolean = false, content: @Composable () -> Unit) = Registry { MouseSarTheme(dark, content) }

    @Test
    fun home() = paparazzi.snapshot { Frame(AppTab.Home, listOf(AppTab.Home, AppTab.Settings)) { HomePage(page) {} } }

    @Test
    fun settings() = paparazzi.snapshot { Frame(AppTab.Settings, visibleTabs(connected = true)) { SettingsPage(page, {}) {} } }

    /** The bar on Android 9 to 11: the page shows through it, unblurred. */
    @Test
    fun clearBar() = paparazzi.snapshot {
        Registry(BarGlass.Clear) {
            Column {
                for (dark in listOf(false, true)) MouseSarTheme(dark) {
                    Box(Modifier.weight(1f).fillMaxWidth()) {
                        val behind = rememberLayerBackdrop()
                        Box(Modifier.fillMaxSize().layerBackdrop(behind).background(MaterialTheme.colorScheme.surface)) { SettingsPage(page, {}) {} }
                        LiquidNavBar(behind, visibleTabs(connected = true), AppTab.Settings, {}, Modifier.align(Alignment.Center).padding(24.dp))
                    }
                }
            }
        }
    }

    /** Drawn with Android 16's own colours, which are all but the same in the dark: the cards must still show on the page. */
    @Test
    fun settingsDark() {
        lateinit var colors: ColorScheme
        paparazzi.snapshot {
            Frame(AppTab.Settings, visibleTabs(connected = true), dark = true) {
                colors = MaterialTheme.colorScheme
                SettingsPage(page, {}) {}
            }
        }
        fun light(colour: Color) = colour.luminance() + 0.05f
        val card = light(colors.surfaceContainerLow) / light(colors.surface)
        val choice = light(colors.surfaceContainerHigh) / light(colors.surfaceContainerLow)
        assertTrue("card on page $card, choice on card $choice", card > 1.08f && choice > 1.08f)
    }

    @Test
    fun touchpadSettings() = paparazzi.snapshot { Page { TouchpadSettings {} } }

    @Test
    fun cursorSettings() = paparazzi.snapshot { Page { CursorSettings {} } }

    @Test
    fun updateDownload() = paparazzi.snapshot {
        Page {
            SettingGroup {
                UpdateRow("正在给 GitHub 和镜像测速…", downloading = true, part = null) { FilledTonalButton({}, enabled = false) { Text("下载并安装") } }
                UpdateRow("正在下载 0.8.6：12.4 MB / 26.4 MB", downloading = true, part = 0.47f) { FilledTonalButton({}, enabled = false) { Text("下载并安装") } }
                UpdateRow("下载完成，SHA256 校验通过（来自 gh-proxy.com）", downloading = false, part = 1f) { FilledTonalButton({}) { Text("安装") } }
            }
        }
    }

    @Test
    fun connectionSettings() = paparazzi.snapshot { Page { ConnectionSettings {} } }

    @Test
    fun pairing() = paparazzi.snapshot { Page { PairPage(PairTarget()) {} } }

    @Test
    fun popup() = paparazzi.snapshot { Page { PopupComposePage({}) {} } }

    /** The 悬浮窗 as wide as usual, and as narrow as it gets. */
    @Test
    fun floating() = paparazzi.snapshot {
        Page {
            Column(Modifier.fillMaxSize().padding(16.dp), Arrangement.spacedBy(16.dp)) {
                for (width in listOf(320.dp, 240.dp)) {
                    Box(Modifier.size(width, 260.dp)) {
                        FloatingWindow({ WindowRect(0, 0, 0, 0) }, { 1080 to 2400 }, {}, {}, {}, {}, {})
                    }
                }
            }
        }
    }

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

    /** Every style of the 独立光标, which 投屏 draws here: they have to look as on the PC (CI's cursor sheet). */
    @Test
    fun cursors() = paparazzi.snapshot {
        Canvas(Modifier.fillMaxSize().background(Brush.horizontalGradient(0.5f to Color(0xFFECEFF4), 0.5f to Color(0xFF202228)))) {
            val cell = size.width / 4
            CursorStyle.entries.forEachIndexed { i, style ->
                val motion = CursorMotion().apply { jumpTo(cell * (i % 4 + 0.35f), cell * (i / 4 + 0.6f)) }
                val figure = CursorFigure(cell * 0.32f, 1.dp.toPx(), CursorAppearance.Default, style)
                drawIntoCanvas { figure.drawMoving(it.nativeCanvas, motion, null, 0.1f) }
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
            Column(Modifier.padding(page).padding(horizontal = 14.dp)) {
                ControlHeader("DESKTOP-7Q2", there = true, CursorMode.Independent, {}, {})
                TouchpadScreen({}, Modifier.fillMaxSize().padding(vertical = 8.dp))
            }
        }
    }

    @Test
    fun keyboard() = paparazzi.snapshot {
        Frame(AppTab.Keyboard, visibleTabs(connected = true)) {
            Column(Modifier.padding(page).padding(horizontal = 14.dp)) {
                ControlHeader("书房里那台名字特别特别长的电脑", there = false, CursorMode.Takeover, {}, {})
                KeyboardScreen({}, Modifier.fillMaxSize().padding(vertical = 8.dp), fullKeyboard = false)
            }
        }
    }

    @Test
    fun cast() = paparazzi.snapshot {
        Frame(AppTab.Cast, visibleTabs(connected = true), dark = true) { CastScreen(page, sideways = false, full = false) {} }
    }

    @Test
    fun castSideways() {
        paparazzi.unsafeUpdateConfig(DeviceConfig.PIXEL_6.copy(orientation = ScreenOrientation.LANDSCAPE))
        paparazzi.snapshot {
            Frame(AppTab.Cast, visibleTabs(connected = true), sideways = true, dark = true) {
                CastScreen(PaddingValues(start = 118.dp, end = 14.dp), sideways = true, full = false) {}
            }
        }
    }

    @Test
    fun send() = paparazzi.snapshot { Page { SendPage({}, {}) {} } }

    @Test
    fun transfers() {
        val pc = PairedPc("f", "电脑", "10.0.0.2", 47831)
        val files = listOf(
            Transfer(1, pc, "IMG_20261222_103015.jpg", 3_400_000, false, TransferState.Running, 1_200_000),
            Transfer(2, pc, "一个名字非常非常长所以中间要省略的文件最终版（3）.docx", 18_000, true, TransferState.Done),
            Transfer(3, pc, "会议录像.mp4", 734_003_200, false, TransferState.Failed, problem = "电脑磁盘空间不够"),
            Transfer(4, pc, "截图.png", 220_000, true, TransferState.Waiting),
        )
        paparazzi.snapshot { Page { Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface).padding(16.dp)) { SettingGroup("文件") { files.forEach { TransferRow(it) } } } } }
    }

    private val photos = listOf(
        PcEntry(PcEntryKind.Folder, "2026 年旅行", time = 1_790_000_000),
        PcEntry(PcEntryKind.Folder, "证件", time = 1_780_000_000),
        PcEntry(PcEntryKind.File, "IMG_20261222_103015.jpg", 3_400_000, 1_797_900_000),
        PcEntry(PcEntryKind.File, "一个名字非常非常长所以要折成两行才放得下的文件最终版（3）.docx", 18_000, 1_797_000_000),
        PcEntry(PcEntryKind.File, "会议录像.mp4", 734_003_200, 1_796_000_000),
    )

    /** 浏览电脑磁盘: where it starts, in a folder, and with files picked. */
    @Composable
    private fun Browse(path: String = "") {
        val drives = listOf("桌面", "下载", "文档", "图片").map { PcEntry(PcEntryKind.Place, it, path = it) } +
            PcEntry(PcEntryKind.Drive, "Windows (C:)", 88_000_000_000, path = "C:\\") + PcEntry(PcEntryKind.Drive, "数据 (D:)", 1_200_000_000_000, path = "D:\\")
        val known = remember { mutableStateMapOf("" to drives, "D:\\照片" to photos) }
        val trail = if (path.isEmpty()) emptyList() else listOf(Crumb("数据 (D:)", "D:\\"), Crumb("照片", path))
        BrowseFolders("pc", { known.getValue(it) }, emptyList(), {}, { _, _ -> }, {}, known = known, start = trail)
    }

    @Test
    fun browseDrives() = paparazzi.snapshot { Page { Browse() } }

    @Test
    fun browseFolder() = paparazzi.snapshot { Page { Browse("D:\\照片") } }

    @Test
    fun browsePicked() = paparazzi.snapshot {
        Page(dark = true) {
            SubPageFrame("照片", {}, scrolling = false) {
                Box(Modifier.weight(1f)) { FolderRows(photos, setOf(photos[2].name, photos[4].name), {}) {} }
                PickedBar(listOf(photos[2], photos[4]), all = false, {}, {}, {})
            }
        }
    }

    /** 投什么, and the bar over the picture of a window that is controlled on its own. */
    @Test
    fun castTargets() = paparazzi.snapshot {
        Page(dark = true) {
            Surface(Modifier.fillMaxSize()) { CastTargetList(
                listOf(DisplayInfo(0, "显示器 1", 2560, 1440, true), DisplayInfo(1, "显示器 2", 1920, 1080, false)),
                listOf(
                    WindowInfo(1, "预算 2027.xlsx - Excel", "Microsoft Excel", 1600, 1000, false),
                    WindowInfo(2, "一个标题特别特别长的网页，长到一行根本放不下 - Microsoft Edge", "Microsoft Edge", 1280, 900, false),
                    WindowInfo(3, "随便写写.txt - 记事本", "记事本", 800, 600, true),
                ),
                display = 0, window = 1, {}, {},
            ) }
        }
    }

    @Test
    fun castWindowBar() = paparazzi.snapshot {
        Page(dark = true) {
            Column(Modifier.padding(6.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                WindowBar("预算 2027.xlsx - Excel", WindowCondition.Normal, false, {}, {}, {}, {})
                WindowBar("预算 2027.xlsx - Excel", WindowCondition.Normal, true, {}, {}, {}, {})
                WindowBar("随便写写.txt - 记事本", WindowCondition.Minimized, false, {}, {}, {}, {})
                WindowBar("某个游戏", WindowCondition.IgnoresInput, false, {}, {}, {}, {})
                FoldedWindowBar(trouble = false) {}
                FoldedWindowBar(trouble = true) {}
            }
        }
    }

    /** 投屏 with its keyboard panel, upright (function keys) and sideways (the whole keyboard). */
    @Test
    fun castKeyboard() = paparazzi.snapshot { Page(dark = true) { Panel(Modifier.height(300.dp), full = false) } }

    @Test
    fun castKeyboardSideways() {
        paparazzi.unsafeUpdateConfig(DeviceConfig.PIXEL_6.copy(orientation = ScreenOrientation.LANDSCAPE))
        paparazzi.snapshot { Page(dark = true) { Panel(Modifier.height(230.dp), full = true) } }
    }

    @Composable
    private fun Panel(modifier: Modifier, full: Boolean) = Box(Modifier.fillMaxSize().background(Color.Black), Alignment.BottomCenter) {
        Surface(modifier.fillMaxWidth().padding(6.dp), RoundedCornerShape(22.dp), MaterialTheme.colorScheme.surfaceContainerLow) {
            KeyboardScreen({}, Modifier.padding(8.dp), fitHeight = true, fullKeyboard = full, onClose = {})
        }
    }
}

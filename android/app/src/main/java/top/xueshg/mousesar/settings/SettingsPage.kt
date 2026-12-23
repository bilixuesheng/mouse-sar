package top.xueshg.mousesar.settings

import android.os.Build
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.home.CurrentPcCard
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.ui.ChoiceRow
import top.xueshg.mousesar.ui.ListRow
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.PageRow
import top.xueshg.mousesar.ui.PageTitle
import top.xueshg.mousesar.ui.SettingGroup
import top.xueshg.mousesar.ui.SliderRow
import top.xueshg.mousesar.ui.SubPage
import top.xueshg.mousesar.ui.SubPageFrame
import top.xueshg.mousesar.ui.SwitchRow
import top.xueshg.mousesar.ui.hasDynamicColor
import top.xueshg.mousesar.shell.hasLiquidGlass
import top.xueshg.mousesar.update.UpdateSection
import java.util.Locale
import kotlin.math.roundToInt

/** 设置: the connected 电脑端 (connected, the bar has no 主页), 设备名称, and rows that lead to a page per subject. */
@Composable
fun SettingsPage(padding: PaddingValues, open: (SubPage) -> Unit, openFloating: () -> Unit) {
    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(padding).padding(horizontal = 16.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Column(Modifier.widthIn(max = 640.dp).fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(18.dp)) {
            PageTitle("设置")
            CurrentPcCard(onSend = { open(SubPage.Send) }, onPopup = { open(SubPage.Popup) }, openFloating)
            SettingGroup("控制电脑") {
                PageRow("触控板与键盘", "灵敏度、滚动、双击拖动、振动", MouseSarIcons.Touchpad) { open(SubPage.Touchpad) }
                PageRow("独立光标", "大小、颜色、发光、设备名标签", MouseSarIcons.Cursor) { open(SubPage.Cursor) }
                PageRow("投屏", "分辨率、码率、兼容方式", MouseSarIcons.Cast) { open(SubPage.Cast) }
                PageRow("悬浮窗", "透明度、小球大小、位置", MouseSarIcons.Floating) { open(SubPage.Floating) }
            }
            SettingGroup("应用") {
                DeviceNameSetting()
                PageRow("连接与后台", "自动连接、后台保持连接", MouseSarIcons.Link) { open(SubPage.Connection) }
                PageRow("外观", "深色模式、配色、动画", MouseSarIcons.Contrast) { open(SubPage.Appearance) }
                PageRow("关于与更新", "版本、检查更新、更新镜像", MouseSarIcons.Info) { open(SubPage.About) }
            }
            Spacer(Modifier.height(8.dp))
        }
    }
}

@Composable
fun TouchpadSettings(onBack: () -> Unit) = SubPageFrame("触控板与键盘", onBack) {
    val settings = AppSettings.get(LocalContext.current)
    SettingGroup("光标", note = "接管光标时 Windows 还会按自己的指针速度设置加速；独立光标用 Mouse SAR 自己的加速。") {
        val range = AppSettings.MIN_SENSITIVITY..AppSettings.MAX_SENSITIVITY
        SliderRow("接管光标灵敏度", times(settings.sensitivityTakeover), settings.sensitivityTakeover, range) { settings.sensitivityTakeover = it }
        SliderRow("独立光标灵敏度", times(settings.sensitivityIndependent), settings.sensitivityIndependent, range) { settings.sensitivityIndependent = it }
    }
    SettingGroup("手势") {
        SliderRow("滚动速度", times(settings.scrollSpeed), settings.scrollSpeed, AppSettings.MIN_SCROLL_SPEED..AppSettings.MAX_SCROLL_SPEED) { settings.scrollSpeed = it }
        SwitchRow("自然滚动", "内容跟着手指走；关闭后双指下滑向下滚动", settings.naturalScroll) { settings.naturalScroll = it }
        SwitchRow("双击按住拖动", "点一下再按住滑动，就是按着左键拖；关闭后单击没有延迟", settings.tapDrag) { settings.tapDrag = it }
    }
    SettingGroup("手感") {
        SwitchRow("振动反馈", "点击、按键和开关时轻轻振一下", settings.haptics) { settings.haptics = it }
        SwitchRow("控制时屏幕常亮", "停在触控板、键盘或投屏时手机不会自动熄屏", settings.keepScreenOn) { settings.keepScreenOn = it }
    }
}

@Composable
fun CastSettings(onBack: () -> Unit) = SubPageFrame("投屏", onBack) {
    val settings = AppSettings.get(LocalContext.current)
    SettingGroup("画面", note = "下次进入投屏时生效。显示器在投屏页的“画面设置”里选。") {
        ChoiceRow("分辨率", "越低越流畅", CAST_HEIGHTS, settings.castMaxHeight) { settings.castMaxHeight = it }
        ChoiceRow("帧率", CAST_RATES_HINT, CAST_RATES, settings.castFps) { settings.castFps = it }
        ChoiceRow("码率", "自动：网络变差时降低码率和分辨率，画面不断流", CAST_BITRATES, settings.castBitrateKbps) { settings.castBitrateKbps = it }
        SwitchRow("兼容方式", "电脑端不用显卡编码，最高 1080p 30 帧。画面不正常时打开", settings.castCompatible) { settings.castCompatible = it }
        SwitchRow("显示帧率和延迟", CAST_READOUT_HINT, settings.castReadout) { settings.castReadout = it }
    }
}

@Composable
fun FloatingSettings(onBack: () -> Unit, openFloating: () -> Unit) = SubPageFrame("悬浮窗", onBack) {
    val settings = AppSettings.get(LocalContext.current)
    SettingGroup(note = "浮在其他 App 上面的小窗，能在触控板和键盘之间切换；拖边缘调大小，可以收起成小球。通知栏的快捷开关里也能打开。") {
        ListRow("打开悬浮窗", icon = MouseSarIcons.Floating, onClick = openFloating)
    }
    SettingGroup("样子") {
        SliderRow("不透明度", "${(settings.floatingAlpha * 100).roundToInt()}%", settings.floatingAlpha, AppSettings.MIN_FLOATING_ALPHA..1f) { settings.floatingAlpha = it }
        SliderRow(
            "小球大小", "${settings.floatingBallSize}", settings.floatingBallSize.toFloat(),
            AppSettings.MIN_BALL_SIZE.toFloat()..AppSettings.MAX_BALL_SIZE.toFloat(),
        ) { settings.floatingBallSize = it.roundToInt() }
        ListRow("恢复默认位置和大小", "窗口拖到找不到的地方时用", onClick = settings::resetFloatingPlace)
    }
}

@Composable
fun AppearanceSettings(onBack: () -> Unit) = SubPageFrame("外观", onBack) {
    val settings = AppSettings.get(LocalContext.current)
    SettingGroup("颜色") {
        ChoiceRow(
            "深色模式", null,
            listOf(AppSettings.THEME_SYSTEM to "跟随系统", AppSettings.THEME_LIGHT to "浅色", AppSettings.THEME_DARK to "深色"), settings.themeMode,
        ) { settings.themeMode = it }
        if (hasDynamicColor()) {
            SwitchRow("壁纸取色", "关闭后用 Mouse SAR 自己的蓝紫色", settings.dynamicColor) { settings.dynamicColor = it }
        }
    }
    SettingGroup("效果") {
        if (hasLiquidGlass(Build.VERSION.SDK_INT)) {
            SwitchRow("液态玻璃导航栏", "关闭后更省电", settings.liquidGlass) { settings.liquidGlass = it }
        }
        SwitchRow("开屏动画", "启动时独立光标点开界面", settings.openingAnimation) { settings.openingAnimation = it }
    }
}

@Composable
fun AboutPage(onBack: () -> Unit) = SubPageFrame("关于与更新", onBack) {
    SettingGroup { UpdateSection() }
    SettingGroup("项目", note = "Mouse SAR，全称 Mouse Smart Android Replacement：用安卓手机控制 Windows 电脑的鼠标、键盘和屏幕。") {
        LinkRow("项目主页", "github.com/bilixuesheng/mouse-sar", "https://github.com/bilixuesheng/mouse-sar")
        LinkRow("第三方许可", "底部导航栏基于 AndroidLiquidGlass 和 Ghost Downloader", "https://github.com/bilixuesheng/mouse-sar/blob/main/THIRD_PARTY_NOTICES.md")
    }
}

@Composable
private fun LinkRow(title: String, subtitle: String, url: String) {
    val links = androidx.compose.ui.platform.LocalUriHandler.current
    // A phone without a browser throws.
    ListRow(title, subtitle, onClick = { runCatching { links.openUri(url) } })
}

/** The tabs a new connection can open, for 连接后先打开. */
val START_TABS = listOf(AppTab.Touchpad, AppTab.Keyboard, AppTab.Cast)

val CAST_HEIGHTS = listOf(0 to "原始", 1080 to "1080p", 720 to "720p", 480 to "480p")
val CAST_BITRATES = listOf(0 to "自动", 2000 to "2M", 5000 to "5M", 10_000 to "10M", 20_000 to "20M")
val CAST_RATES = listOf(120 to "120 帧", 60 to "60 帧", 30 to "30 帧")
const val CAST_RATES_HINT = "120 帧要手机和电脑的屏幕都高于 60 Hz，也更费电、更占网络"
const val CAST_READOUT_HINT = "在画面左上角显示每秒几张、每秒多少数据、解码用时和到电脑的往返时间"

private fun times(value: Float) = String.format(Locale.ROOT, "%.1f", value) + "×"

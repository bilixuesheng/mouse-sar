package top.xueshg.mousesar.settings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.home.CurrentPcCard
import top.xueshg.mousesar.ui.Hint
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.PageTitle
import top.xueshg.mousesar.ui.SectionCard
import top.xueshg.mousesar.ui.SwitchRow
import top.xueshg.mousesar.update.UpdateSection
import java.util.Locale

/** 设置: the connected 电脑端 (connected, the bar has no 主页), 设备名称, 触控板 (two sensitivities, 自然滚动), 独立光标 (preview and colours), 悬浮窗, 更新. */
@Composable
fun SettingsPage(padding: PaddingValues, openFloating: () -> Unit) {
    val settings = AppSettings.get(LocalContext.current)
    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(padding).padding(horizontal = 16.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        PageTitle("设置")
        CurrentPcCard(openFloating)
        SectionCard("这台手机") { DeviceNameSetting() }
        SectionCard("触控板") {
            SensitivitySlider("接管光标灵敏度", settings.sensitivityTakeover) { settings.sensitivityTakeover = it }
            SensitivitySlider("独立光标灵敏度", settings.sensitivityIndependent) { settings.sensitivityIndependent = it }
            Hint("接管光标时 Windows 还会按自己的指针速度设置加速；独立光标用 Mouse SAR 自己的加速。")
            SwitchRow("自然滚动", "内容跟着手指走；关闭后双指下滑向下滚动", settings.naturalScroll) { settings.naturalScroll = it }
            SwitchRow("双击按住拖动", "点一下再按住滑动，就是按着左键拖；关闭后单击没有延迟", settings.tapDrag) { settings.tapDrag = it }
        }
        SectionCard("独立光标") { CursorSettingsSection() }
        SectionCard("悬浮窗") {
            Hint("浮在其他 App 上面的小窗，能在触控板和键盘之间切换；拖边缘调大小，可以收起成小球。")
            FilledTonalButton(onClick = openFloating) {
                Icon(MouseSarIcons.Floating, null, Modifier.size(18.dp))
                Spacer(Modifier.size(8.dp))
                Text("打开悬浮窗")
            }
        }
        SectionCard("更新") { UpdateSection() }
        Spacer(Modifier.height(8.dp))
    }
}

@Composable
private fun SensitivitySlider(title: String, value: Float, onChange: (Float) -> Unit) {
    Text("$title：" + String.format(Locale.ROOT, "%.1f", value) + "×", style = MaterialTheme.typography.bodyLarge)
    Slider(value = value, onValueChange = onChange, valueRange = AppSettings.MIN_SENSITIVITY..AppSettings.MAX_SENSITIVITY)
}

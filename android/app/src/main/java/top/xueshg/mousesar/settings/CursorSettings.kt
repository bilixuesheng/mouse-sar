package top.xueshg.mousesar.settings

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.border
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.PointerInputScope
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.core.protocol.CursorAppearance
import top.xueshg.mousesar.core.protocol.CursorLabel
import top.xueshg.mousesar.ui.SettingGroup
import top.xueshg.mousesar.ui.SliderRow
import top.xueshg.mousesar.ui.SubPageFrame
import top.xueshg.mousesar.ui.SwitchRow
import android.graphics.Color as AndroidColor
import androidx.compose.material3.ButtonDefaults
import kotlin.math.roundToInt

/** The 8 预设色 offered for both the edge and the glow. */
private val Presets = listOf(0xFFFFFF, 0x1C94FF, 0x06B6D4, 0x22C55E, 0xEAB308, 0xF97316, 0xEF4444, 0xA855F7)
private val LabelPresets = listOf(CursorLabel.DEFAULT_FILL) + Presets

/** 光标大小 and 标签大小 change in steps of this many percent. */
private const val SIZE_STEP = 10

private val LabelSizes = 50f..200f

/**
 * 独立光标 look: size, edge colour, glow colour (each a preset or any colour from the picker) and glow strength; and its name
 * label: the name, size and colour. The cursor's fill is always black, so there is deliberately no setting for it. Every
 * change reaches the 电脑端 at once, and shows in the preview, which stays in sight.
 */
@Composable
fun CursorSettings(onBack: () -> Unit) = SubPageFrame("独立光标", onBack, pinned = { LookPreview() }) {
    val settings = AppSettings.get(LocalContext.current)
    var picking by remember { mutableStateOf<String?>(null) }

    fun sync() = ConnectionManager.send(listOf(settings.cursorAppearance, settings.cursorLabel))

    SettingGroup(note = "光标填充固定为黑色。") {
        SliderRow(
            "光标大小", "${settings.cursorSizePercent}%", settings.cursorSizePercent.toFloat(),
            CursorAppearance.MIN_SIZE_PERCENT.toFloat()..CursorAppearance.MAX_SIZE_PERCENT.toFloat(),
        ) {
            val percent = (it / SIZE_STEP).roundToInt() * SIZE_STEP
            if (percent != settings.cursorSizePercent) { settings.cursorSizePercent = percent; sync() }
        }
        ColorRow("边缘颜色", settings.cursorEdgeRgb, onPreset = { settings.cursorEdgeRgb = it; sync() }, onCustom = { picking = "edge" })
        ColorRow("发光颜色", settings.cursorGlowRgb, onPreset = { settings.cursorGlowRgb = it; sync() }, onCustom = { picking = "glow" })
        SliderRow("发光强度", "${settings.cursorGlowStrength}%", settings.cursorGlowStrength.toFloat(), 0f..100f) {
            settings.cursorGlowStrength = it.toInt()
            sync()
        }
    }
    SettingGroup("设备名标签") {
        SwitchRow("显示设备名标签", "在光标旁显示这台手机的名字，方便区分是谁的光标", settings.cursorShowLabel) {
            settings.cursorShowLabel = it
            sync()
        }
        if (settings.cursorShowLabel) {
            DeviceNameSetting()
            SliderRow("标签大小", "${settings.cursorLabelPercent}%", settings.cursorLabelPercent.toFloat(), LabelSizes) {
                val percent = (it / SIZE_STEP).roundToInt() * SIZE_STEP
                if (percent != settings.cursorLabelPercent) { settings.cursorLabelPercent = percent; sync() }
            }
            SwitchRow("标签跟着光标变大小", if (settings.cursorLabelFollows) null else "光标放大缩小时，标签不变", settings.cursorLabelFollows) {
                settings.cursorLabelFollows = it
                sync()
            }
            ColorRow("标签底色", settings.cursorLabelRgb, onPreset = { settings.cursorLabelRgb = it; sync() }, onCustom = { picking = "label" }, LabelPresets)
        }
    }

    when (picking) {
        "edge" -> ColorPickerDialog(settings.cursorEdgeRgb, onDismiss = { picking = null }) {
            settings.cursorEdgeRgb = it
            sync()
            picking = null
        }
        "glow" -> ColorPickerDialog(settings.cursorGlowRgb, onDismiss = { picking = null }) {
            settings.cursorGlowRgb = it
            sync()
            picking = null
        }
        "label" -> ColorPickerDialog(settings.cursorLabelRgb, onDismiss = { picking = null }) {
            settings.cursorLabelRgb = it
            sync()
            picking = null
        }
    }
}

@Composable
private fun LookPreview() = SettingGroup(note = "拖动试试，轻点是点击。") {
    val settings = AppSettings.get(LocalContext.current)
    CursorPreview(
        settings.cursorAppearance,
        if (settings.cursorShowLabel) ConnectionManager.deviceName(LocalContext.current) else null,
        settings.cursorLabel,
    )
}

@Composable
private fun ColorRow(title: String, selected: Int, onPreset: (Int) -> Unit, onCustom: () -> Unit, presets: List<Int> = Presets) {
    Column(Modifier.fillMaxWidth().background(MaterialTheme.colorScheme.surfaceContainerLow).padding(vertical = 12.dp), Arrangement.spacedBy(10.dp)) {
        Text(title, style = MaterialTheme.typography.bodyLarge, modifier = Modifier.padding(horizontal = 16.dp))
        Row(Modifier.horizontalScroll(rememberScrollState()).padding(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            presets.forEach { rgb -> Swatch(rgb, selected == rgb) { onPreset(rgb) } }
            // 自由取色: a rainbow swatch, ringed when the current colour is not a preset.
            Box(
                Modifier.size(36.dp).clip(CircleShape)
                    .background(Brush.sweepGradient(listOf(Color.Red, Color.Yellow, Color.Green, Color.Cyan, Color.Blue, Color.Magenta, Color.Red)))
                    .border(if (selected !in presets) 3.dp else 1.dp, MaterialTheme.colorScheme.primary.takeIf { selected !in presets } ?: MaterialTheme.colorScheme.outlineVariant, CircleShape)
                    .clickable(onClick = onCustom),
            )
        }
    }
}

@Composable
private fun Swatch(rgb: Int, selected: Boolean, onClick: () -> Unit) {
    Box(
        Modifier.size(36.dp).clip(CircleShape).background(rgbColor(rgb))
            .border(if (selected) 3.dp else 1.dp, if (selected) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.outlineVariant, CircleShape)
            .clickable(onClick = onClick),
    )
}

/** 取色盘: saturation/brightness square plus a hue bar. */
@Composable
private fun ColorPickerDialog(initial: Int, onDismiss: () -> Unit, onPick: (Int) -> Unit) {
    val start = remember { FloatArray(3).also { AndroidColor.colorToHSV(AndroidColor.rgb(initial shr 16 and 0xFF, initial shr 8 and 0xFF, initial and 0xFF), it) } }
    var hue by remember { mutableFloatStateOf(start[0]) }
    var saturation by remember { mutableFloatStateOf(start[1]) }
    var value by remember { mutableFloatStateOf(start[2]) }
    val rgb = AndroidColor.HSVToColor(floatArrayOf(hue, saturation, value)) and 0xFFFFFF

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("选择颜色") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                val pure = Color.hsv(hue, 1f, 1f)
                Canvas(
                    Modifier.fillMaxWidth().aspectRatio(1.4f).clip(RoundedCornerShape(12.dp))
                        .pointerInput(Unit) { trackFraction { x, y -> saturation = x; value = 1f - y } },
                ) {
                    drawRect(Brush.horizontalGradient(listOf(Color.White, pure)))
                    drawRect(Brush.verticalGradient(listOf(Color.Transparent, Color.Black)))
                    drawCircle(Color.White, 10.dp.toPx(), Offset(saturation * size.width, (1f - value) * size.height), style = Stroke(3.dp.toPx()))
                }
                Canvas(
                    Modifier.fillMaxWidth().height(28.dp).clip(RoundedCornerShape(14.dp))
                        .pointerInput(Unit) { trackFraction { x, _ -> hue = x * 360f } },
                ) {
                    drawRect(Brush.horizontalGradient((0..6).map { Color.hsv(it * 60f % 360f, 1f, 1f) }))
                    drawCircle(Color.White, size.height / 2 - 2.dp.toPx(), Offset(hue / 360f * size.width, size.height / 2), style = Stroke(3.dp.toPx()))
                }
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    Box(Modifier.size(36.dp).clip(CircleShape).background(rgbColor(rgb)).border(1.dp, MaterialTheme.colorScheme.outlineVariant, CircleShape))
                    Text("#%06X".format(rgb), style = MaterialTheme.typography.titleMedium)
                }
            }
        },
        confirmButton = { TextButton(onClick = { onPick(rgb) }, shapes = ButtonDefaults.shapes()) { Text("确定") } },
        dismissButton = { TextButton(onClick = onDismiss, shapes = ButtonDefaults.shapes()) { Text("取消") } },
    )
}

/** Reports the finger's position as fractions 0..1 of the area while it presses or drags. */
private suspend fun PointerInputScope.trackFraction(onChange: (Float, Float) -> Unit) {
    awaitEachGesture {
        var change = awaitFirstDown()
        while (true) {
            onChange((change.position.x / size.width).coerceIn(0f, 1f), (change.position.y / size.height).coerceIn(0f, 1f))
            change.consume()
            val event = awaitPointerEvent()
            change = event.changes.firstOrNull { it.id == change.id } ?: break
            if (!change.pressed) break
        }
    }
}

private fun rgbColor(rgb: Int) = Color(0xFF000000.toInt() or rgb)

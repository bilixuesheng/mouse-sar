package top.xueshg.mousesar.ui

import android.provider.Settings
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animate
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.colorResource
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.R
import top.xueshg.mousesar.core.protocol.CursorAppearance
import top.xueshg.mousesar.settings.AppSettings
import kotlin.math.PI
import kotlin.math.hypot
import kotlin.math.sin

// As big as in res/drawable/splash_cursor.xml, which the system shows until this takes over.
private val ArrowSize = 76.dp
private val GlowRadius = 90.dp
private const val MILLIS = 900

// Fractions of the whole: the cursor presses down and up, and the app opens from its tip at the bottom of the press.
private const val PRESS_START = 0.12f
private const val PRESS_END = 0.42f
private const val OPEN_START = 0.27f

/**
 * 开屏动画: the 独立光标 of the splash screen clicks, and the app opens as a growing circle under its tip. Plays once per
 * start, not when it is switched off in 外观 or the phone's animations are off.
 */
@Composable
fun OpeningAnimation() {
    val context = LocalContext.current
    val background = colorResource(R.color.splash_background)
    var playing by rememberSaveable {
        val scale = Settings.Global.getFloat(context.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f)
        mutableStateOf(AppSettings.get(context).openingAnimation && scale > 0f)
    }
    if (!playing || top.xueshg.mousesar.Lab["opening"]) return
    var time by remember { mutableFloatStateOf(0f) }
    LaunchedEffect(Unit) {
        animate(0f, 1f, animationSpec = tween(MILLIS, easing = LinearEasing)) { value, _ -> time = value }
        playing = false
    }
    OpeningFrame({ time }, background)
}

/** One moment of the animation, [time] from 0 to 1. */
@Composable
fun OpeningFrame(time: () -> Float, background: Color) {
    val look = CursorAppearance.Default
    // Offscreen, so the circle can be cut out of the cover and the app shows through.
    Canvas(Modifier.fillMaxSize().graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }) {
        val t = time()
        val arrow = ArrowSize.toPx()
        val tip = Offset(center.x - CursorShape.CENTRE_X * arrow, center.y - CursorShape.CENTRE_Y * arrow)
        drawRect(background)
        val glow = Color(0xFF000000 or look.glowRgb.toLong())
        val glowRadius = GlowRadius.toPx()
        drawCircle(Brush.radialGradient(0f to glow.copy(alpha = 0.5f), 0.5f to glow.copy(alpha = 0.22f), 1f to glow.copy(alpha = 0f), center = center, radius = glowRadius), glowRadius)

        val open = ((t - OPEN_START) / (1 - OPEN_START)).coerceIn(0f, 1f)
        if (open > 0f) {
            val grown = EmphasizedDecelerate.transform(open)
            val radius = grown * hypot(maxOf(tip.x, size.width - tip.x), maxOf(tip.y, size.height - tip.y))
            drawCircle(Color.Black, radius, tip, blendMode = BlendMode.Clear)
            drawCircle(glow.copy(alpha = 0.35f * (1 - open)), radius, tip, style = Stroke(10.dp.toPx()))
        }

        val alpha = 1f - ((open - 0.25f) / 0.35f).coerceIn(0f, 1f)
        if (alpha > 0f) {
            val press = ((t - PRESS_START) / (PRESS_END - PRESS_START)).coerceIn(0f, 1f)
            val scale = 1f - 0.2f * sin(PI.toFloat() * press)
            drawIntoCanvas { canvas ->
                val figure = CursorFigure(arrow, 1.dp.toPx(), look)
                with(canvas.nativeCanvas) {
                    saveLayerAlpha(0f, 0f, size.width, size.height, (255 * alpha).toInt())
                    translate(tip.x, tip.y)
                    scale(scale, scale)
                    figure.draw(this)
                    restore()
                }
            }
        }
    }
}

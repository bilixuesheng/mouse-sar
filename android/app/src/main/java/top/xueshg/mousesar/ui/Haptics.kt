package top.xueshg.mousesar.ui

import android.os.Build
import android.os.VibrationAttributes
import android.os.VibrationEffect
import android.os.Vibrator
import android.view.View
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.graphicsLayer
import top.xueshg.mousesar.settings.AppSettings

/** What a [buzz] is for: choosing something, or pressing a key or a mouse button. */
enum class Buzz { Tick, Key }

/**
 * A short vibration, unless 振动反馈 is off in 设置. Goes to the vibrator itself: the usual haptic feedback stays silent
 * on phones whose own touch vibration is off, and these keys stand for real ones.
 */
fun View.buzz(kind: Buzz = Buzz.Tick) {
    if (!AppSettings.get(context).haptics) return
    val vibrator = context.getSystemService(Vibrator::class.java)?.takeIf { it.hasVibrator() } ?: return
    val key = kind == Buzz.Key
    val effect = when {
        Build.VERSION.SDK_INT >= 29 -> VibrationEffect.createPredefined(if (key) VibrationEffect.EFFECT_CLICK else VibrationEffect.EFFECT_TICK)
        vibrator.hasAmplitudeControl() -> VibrationEffect.createOneShot(if (key) 16 else 10, if (key) 150 else 80)
        else -> VibrationEffect.createOneShot(if (key) 18 else 10, VibrationEffect.DEFAULT_AMPLITUDE)
    }
    if (Build.VERSION.SDK_INT >= 33) {
        vibrator.vibrate(effect, VibrationAttributes.createForUsage(VibrationAttributes.USAGE_PHYSICAL_EMULATION))
    } else {
        vibrator.vibrate(effect)
    }
}

private const val PRESSED_SCALE = 0.9f

/**
 * Shrinks while [pressed] and springs back after; however short the tap, all of it shows. Goes after the modifier that
 * takes the touches, whose area must not shrink under the finger.
 */
@Composable
fun Modifier.shrinkWhile(pressed: Boolean): Modifier {
    val scale = remember { Animatable(1f) }
    LaunchedEffect(pressed) {
        if (pressed) {
            scale.snapTo(minOf(scale.value, 0.98f)) // marks the press for the branch below, which may come within a frame
            scale.animateTo(PRESSED_SCALE, tween(70))
        } else if (scale.value < 1f) {
            if (scale.value > PRESSED_SCALE) scale.animateTo(PRESSED_SCALE, tween(50))
            scale.animateTo(1f, spring(Spring.DampingRatioMediumBouncy, Spring.StiffnessMedium))
        }
    }
    return graphicsLayer { scaleX = scale.value; scaleY = scale.value }
}

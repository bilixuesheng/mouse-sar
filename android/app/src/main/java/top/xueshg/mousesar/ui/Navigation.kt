package top.xueshg.mousesar.ui

import androidx.compose.animation.AnimatedContentTransitionScope
import androidx.compose.animation.AnimatedContentTransitionScope.SlideDirection
import androidx.compose.animation.AnimatedVisibilityScope
import androidx.compose.animation.ContentTransform
import androidx.compose.animation.ExperimentalSharedTransitionApi
import androidx.compose.animation.SharedTransitionScope
import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.shell.AppTab

/**
 * The pages that open on top of the tabs, over the whole window. [container]: the page grows out of the button that
 * opened it (Material's container transform); the others slide in from the side.
 */
enum class SubPage(val container: Boolean = false) {
    Touchpad, Cursor, Cast, Floating, Connection, Appearance, About,
    Send(container = true),
    Popup(container = true),
    Browse(container = true),
    Pair(container = true),
}

// Material 3's emphasized easings and durations, as Ghost Downloader's Android app moves between its pages.
val EmphasizedDecelerate = CubicBezierEasing(0.05f, 0.7f, 0.1f, 1f)
val EmphasizedAccelerate = CubicBezierEasing(0.3f, 0f, 0.8f, 0.15f)
private const val ENTER = 400
private const val EXIT = 200

/** Between the tabs (null) and a [SubPage]: in from the end, back out to it; or only a fade around a container transform. */
fun AnimatedContentTransitionScope<SubPage?>.pageTransition(): ContentTransform {
    if ((targetState ?: initialState)?.container == true) {
        return fadeIn(tween(ENTER, easing = EmphasizedDecelerate)) togetherWith fadeOut(tween(EXIT + 100))
    }
    val towards = if (targetState != null) SlideDirection.Start else SlideDirection.End
    return fadeIn(tween(ENTER, easing = EmphasizedDecelerate)) + slideIntoContainer(towards, tween(ENTER, easing = EmphasizedDecelerate)) togetherWith
        fadeOut(tween(EXIT, easing = EmphasizedAccelerate)) + slideOutOfContainer(towards, tween(EXIT, easing = EmphasizedAccelerate))
}

/** Between tabs: the old page fades out, the new one fades in while it settles from the side its tab lies on. */
fun AnimatedContentTransitionScope<AppTab>.tabTransition(vertical: Boolean): ContentTransform {
    val side = if (targetState.ordinal > initialState.ordinal) 1 else -1
    val settle = tween<androidx.compose.ui.unit.IntOffset>(ENTER, easing = EmphasizedDecelerate)
    val slide = if (vertical) slideInVertically(settle) { side * it / 12 } else slideInHorizontally(settle) { side * it / 8 }
    return fadeIn(tween(ENTER - 100, delayMillis = 60)) + slide togetherWith fadeOut(tween(EXIT / 2))
}

@OptIn(ExperimentalSharedTransitionApi::class)
val LocalSharedTransition = compositionLocalOf<SharedTransitionScope?> { null }
val LocalPageVisibility = compositionLocalOf<AnimatedVisibilityScope?> { null }

/**
 * Marks both ends of a container transform with the same [key]: the button here and the page it opens turn into each
 * other. Does nothing where there is no page transition around it (the 悬浮窗, screenshot tests).
 */
@OptIn(ExperimentalSharedTransitionApi::class)
@Composable
fun Modifier.sharedContainer(key: String): Modifier {
    val transition = LocalSharedTransition.current ?: return this
    val page = LocalPageVisibility.current ?: return this
    return with(transition) {
        sharedBounds(
            rememberSharedContentState(key),
            animatedVisibilityScope = page,
            enter = fadeIn(tween(ENTER / 2)),
            exit = fadeOut(tween(ENTER / 2)),
            boundsTransform = { _, _ -> tween(ENTER + 50, easing = EmphasizedDecelerate) },
            clipInOverlayDuringTransition = OverlayClip(RoundedCornerShape(28.dp)),
        )
    }
}

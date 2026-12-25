package top.xueshg.mousesar.ui

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedContentTransitionScope
import androidx.compose.animation.AnimatedContentTransitionScope.SlideDirection
import androidx.compose.animation.AnimatedVisibilityScope
import androidx.compose.animation.ContentTransform
import androidx.compose.animation.EnterTransition
import androidx.compose.animation.ExperimentalSharedTransitionApi
import androidx.compose.animation.SharedTransitionLayout
import androidx.compose.animation.SharedTransitionScope
import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import top.xueshg.mousesar.shell.AppTab

/**
 * The pages that open on top of the tabs, over the whole window. [container]: the page grows out of the button that
 * opened it (Material's container transform); the others slide in from the side. A page lies over the ones before it
 * in this list, so one that is opened from another comes after it.
 */
enum class SubPage(val container: Boolean = false) {
    Touchpad, Cursor, Cast, Floating, Connection, Appearance, About,
    Send(container = true),
    Popup(container = true),
    Browse(container = true),
    Pair(container = true),
}

private val SubPage?.depth get() = if (this == null) 0f else 1f + ordinal

// Material 3's emphasized easings and durations, as Ghost Downloader's Android app moves between its pages.
val EmphasizedDecelerate = CubicBezierEasing(0.05f, 0.7f, 0.1f, 1f)
val EmphasizedAccelerate = CubicBezierEasing(0.3f, 0f, 0.8f, 0.15f)
private const val ENTER = 400
private const val EXIT = 200
private const val SOLID = 50

/**
 * Between the tabs (null) and a [SubPage]: in from the end, back out to it; or only a fade around a container transform.
 * The page that was opened lies on top both ways, and never lets the one under it through while it slides.
 */
private fun AnimatedContentTransitionScope<SubPage?>.pageTransition(): ContentTransform {
    if ((targetState ?: initialState)?.container == true) {
        return fadeIn(tween(ENTER, easing = EmphasizedDecelerate)) togetherWith fadeOut(tween(EXIT + 100))
    }
    val opening = targetState != null
    val towards = if (opening) SlideDirection.Start else SlideDirection.End
    val enter = slideIntoContainer(towards, tween(ENTER, easing = EmphasizedDecelerate))
    val exit = slideOutOfContainer(towards, tween(EXIT, easing = EmphasizedAccelerate))
    return if (opening) enter togetherWith fadeOut(tween(EXIT, easing = EmphasizedAccelerate)) + exit
    else fadeIn(tween(ENTER, easing = EmphasizedDecelerate)) + enter togetherWith exit
}

/**
 * The tabs (null) or the [SubPage] over them, moving from one to the other. Each keeps its place while another shows.
 * [under]: the page that [page] was opened from, null for the tabs.
 */
@OptIn(ExperimentalSharedTransitionApi::class)
@Composable
fun Pages(page: SubPage?, modifier: Modifier = Modifier, under: SubPage? = null, content: @Composable (SubPage?) -> Unit) {
    val places = rememberSaveableStateHolder()
    SharedTransitionLayout(modifier) {
        AnimatedContent(page, Modifier.fillMaxSize(), transitionSpec = { pageTransition().apply { targetContentZIndex = targetState.depth } }, label = "page") { shown ->
            // Remembered: going back forgets it at once, while the page still has to find its way into its button.
            val place = remember { PagePlace(shown, openedFrom = under) }
            CompositionLocalProvider(LocalSharedTransition provides this@SharedTransitionLayout, LocalPageVisibility provides this, LocalPagePlace provides place) {
                places.SaveableStateProvider(shown?.name ?: "tabs") { content(shown) }
            }
        }
    }
}

/** Between tabs: the old page fades out, the new one fades in while it settles from the side its tab lies on. */
fun AnimatedContentTransitionScope<AppTab>.tabTransition(vertical: Boolean): ContentTransform {
    if (top.xueshg.mousesar.Lab["fade"]) return EnterTransition.None togetherWith androidx.compose.animation.ExitTransition.None
    val side = if (targetState.ordinal > initialState.ordinal) 1 else -1
    val settle = tween<androidx.compose.ui.unit.IntOffset>(ENTER, easing = EmphasizedDecelerate)
    val slide = if (vertical) slideInVertically(settle) { side * it / 12 } else slideInHorizontally(settle) { side * it / 8 }
    return fadeIn(tween(ENTER - 100, delayMillis = 60)) + slide togetherWith fadeOut(tween(EXIT / 2))
}

@OptIn(ExperimentalSharedTransitionApi::class)
val LocalSharedTransition = compositionLocalOf<SharedTransitionScope?> { null }
val LocalPageVisibility = compositionLocalOf<AnimatedVisibilityScope?> { null }

/** Which page this is, and which one it was opened from (null: the tabs). */
private data class PagePlace(val page: SubPage?, val openedFrom: SubPage?)

private val LocalPagePlace = compositionLocalOf { PagePlace(null, null) }

/**
 * Marks both ends of a container transform with the same [key]: the button and the [page] it opens turn into each other.
 * The page lies over the button, solid from soon after it starts to grow until it is almost back to the button's size, so
 * what is under it does not show through. Does nothing where there is no page transition around it (the 悬浮窗,
 * screenshot tests).
 *
 * Several pages may have a button for the same page. Only the one it was opened from belongs to it: two such buttons must
 * not turn into each other when the one page opens the other, they would move below it and come out only at the end.
 */
@OptIn(ExperimentalSharedTransitionApi::class)
@Composable
fun Modifier.sharedContainer(key: String, page: Boolean = false): Modifier {
    val transition = LocalSharedTransition.current ?: return this
    val visibility = LocalPageVisibility.current ?: return this
    val place = LocalPagePlace.current
    val pair = key to if (page) place.openedFrom else place.page
    return with(transition) {
        sharedBounds(
            rememberSharedContentState(pair),
            animatedVisibilityScope = visibility,
            enter = if (page) fadeIn(tween(SOLID)) else EnterTransition.None,
            exit = if (page) fadeOut(tween(100, delayMillis = EXIT - 20)) else fadeOut(tween(SOLID, delayMillis = SOLID)),
            boundsTransform = { _, _ -> tween(ENTER + 50, easing = EmphasizedDecelerate) },
            zIndexInOverlay = if (page) 1f else 0f,
            clipInOverlayDuringTransition = OverlayClip(RoundedCornerShape(28.dp)),
        )
    }
}

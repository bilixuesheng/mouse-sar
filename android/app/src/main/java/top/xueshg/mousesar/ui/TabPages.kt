package top.xueshg.mousesar.ui

import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.tween
import androidx.compose.animation.core.updateTransition
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateSetOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.platform.LocalFocusManager
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import androidx.lifecycle.compose.LocalLifecycleOwner
import top.xueshg.mousesar.shell.AppTab
import kotlin.math.sign

/**
 * The pages of the [tabs], [tab]'s in sight. The old one fades out, the new one fades in while it settles from the side
 * its tab lies on.
 *
 * Building a page takes longer than a frame, so one that was shown stays built while another shows ([AppTab.staysBuilt]).
 * Out of sight it is neither laid out nor drawn nor touched, and its lifecycle is stopped: what a page does only while it
 * shows has to follow [LocalLifecycleOwner] or [LocalPageShown], leaving the composition no longer tells it.
 */
@Composable
fun TabPages(tab: AppTab, tabs: List<AppTab>, vertical: Boolean, content: @Composable (AppTab) -> Unit) {
    val places = rememberSaveableStateHolder()
    val built = remember { mutableStateSetOf<AppTab>() }
    val switch = updateTransition(tab, "tab")
    // The input method belonged to the page that was left.
    val focus = LocalFocusManager.current
    LaunchedEffect(tab) {
        built += tab
        focus.clearFocus()
    }
    Box(Modifier.fillMaxSize()) {
        for (page in AppTab.entries) key(page) {
            val shown = page == tab
            val alpha = switch.animateFloat(
                { if (targetState == page) tween(ENTER - 100, delayMillis = 60) else tween(EXIT / 2) }, label = "alpha",
            ) { if (it == page) 1f else 0f }
            // Which side of the tab in sight it lies on; it goes there once it has faded out.
            val side = switch.animateFloat(
                { if (targetState == page) tween(ENTER, easing = EmphasizedDecelerate) else snap(EXIT / 2) }, label = "side",
            ) { (page.ordinal - it.ordinal).sign.toFloat() }
            val inSight by remember { derivedStateOf { alpha.value > 0f } }
            if (shown || inSight || page in built && page in tabs && page.staysBuilt) {
                Layout(
                    {
                        Box(Modifier.focusProperties { onEnter = { if (!shown) cancelFocusChange() } }.focusGroup()) {
                            PageLife(shown) { places.SaveableStateProvider(page.name) { content(page) } }
                        }
                    },
                    Modifier.fillMaxSize().graphicsLayer {
                        this.alpha = alpha.value
                        if (vertical) translationY = side.value * size.height / 12 else translationX = side.value * size.width / 8
                    },
                ) { (it), constraints ->
                    val placed = if (shown || inSight) it.measure(constraints) else null
                    layout(constraints.maxWidth, constraints.maxHeight) { placed?.place(0, 0) }
                }
            }
        }
    }
}

/** 投屏 streams for as long as it is built. */
private val AppTab.staysBuilt get() = this != AppTab.Cast

/** What a page that is [shown] or not sees around it: a lifecycle of its own, and no buttons growing into pages out of sight. */
@Composable
private fun PageLife(shown: Boolean, content: @Composable () -> Unit) {
    val window = LocalLifecycleOwner.current.lifecycle
    val page = remember { PageLifecycle() }
    val most = if (shown) Lifecycle.State.RESUMED else Lifecycle.State.CREATED
    DisposableEffect(window, most) {
        val follow = LifecycleEventObserver { _, event -> page.lifecycle.currentState = minOf(event.targetState, most) }
        window.addObserver(follow)
        onDispose { window.removeObserver(follow) }
    }
    CompositionLocalProvider(
        LocalLifecycleOwner provides page,
        LocalPageShown provides shown,
        LocalSharedTransition provides LocalSharedTransition.current.takeIf { shown },
        content = content,
    )
}

/**
 * Whether the page around it is in sight. For the pointerInput of anything that holds something down on the 电脑端: as one of
 * its keys this ends the gesture when the page is left with the finger still on it.
 */
val LocalPageShown = compositionLocalOf { true }

private class PageLifecycle : LifecycleOwner {
    override val lifecycle = LifecycleRegistry(this)
}

package top.xueshg.mousesar.ui

import android.Manifest
import android.os.Build
import androidx.activity.compose.BackHandler
import androidx.activity.compose.LocalActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.ExperimentalSharedTransitionApi
import androidx.compose.animation.SharedTransitionLayout
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.slideOutVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.calculateEndPadding
import androidx.compose.foundation.layout.calculateStartPadding
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.systemBars
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.max
import androidx.core.view.WindowCompat
import com.kyant.backdrop.backdrops.layerBackdrop
import com.kyant.backdrop.backdrops.rememberLayerBackdrop
import top.xueshg.mousesar.PopupComposePage
import top.xueshg.mousesar.TouchpadScreen
import top.xueshg.mousesar.cast.CastScreen
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.connection.ConnectionService
import top.xueshg.mousesar.home.HomePage
import top.xueshg.mousesar.home.PairPage
import top.xueshg.mousesar.home.PairTarget
import top.xueshg.mousesar.keyboard.KeyboardScreen
import top.xueshg.mousesar.settings.AboutPage
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.settings.AppearanceSettings
import top.xueshg.mousesar.settings.CastSettings
import top.xueshg.mousesar.settings.ConnectionSettings
import top.xueshg.mousesar.settings.CursorSettings
import top.xueshg.mousesar.settings.FloatingSettings
import top.xueshg.mousesar.settings.SettingsPage
import top.xueshg.mousesar.settings.TouchpadSettings
import top.xueshg.mousesar.shell.AppTab
import top.xueshg.mousesar.shell.visibleTabs
import top.xueshg.mousesar.ui.liquid.liquidBarThickness

/** Space between the bar and the edge of the window it sits at (clear of the system bars and any cutout). */
private val BarMargin = 10.dp

/**
 * The app frame: the current tab's page fills the window and the liquid glass tab bar floats over its bottom, or with
 * the phone sideways over its left side. Connected, the bar offers 触控板 / 键盘 / 投屏 / 设置; otherwise 主页 / 设置.
 * Connecting jumps to the tab chosen in 连接与后台, disconnecting back to 主页. A [SubPage] covers all of it, bar included.
 */
@OptIn(ExperimentalSharedTransitionApi::class)
@Composable
fun AppRoot(openFloating: () -> Unit) {
    val settings = AppSettings.get(LocalContext.current)
    val state by ConnectionManager.state.collectAsState()
    val connected = state is ConnectionManager.State.Connected || state is ConnectionManager.State.Reconnecting
    val tabs = visibleTabs(connected)
    var chosen by rememberSaveable { mutableStateOf(AppTab.Home) }
    var wasConnected by rememberSaveable { mutableStateOf(connected) }
    val startTab = AppTab.entries.firstOrNull { it.name == settings.startTab && it in tabs } ?: tabs.first()
    // Picked here and not only in the effect below, so a page that just went away never shows for a frame.
    val tab = if (chosen in tabs && wasConnected == connected) chosen else startTab
    var subPage by rememberSaveable { mutableStateOf<SubPage?>(null) }
    var pairTarget by remember { mutableStateOf(PairTarget()) }
    LaunchedEffect(connected) {
        if (wasConnected != connected) {
            chosen = tab
            // What was open belonged to the other state: pairing is done, or there is no 电脑端 to send a 弹窗消息 to.
            if (subPage?.container == true) subPage = null
            wasConnected = connected
        }
    }
    // The 投屏 page is black around the picture whatever the theme: what lies on it is always dressed for the dark.
    val dark = isDark(settings) || (tab == AppTab.Cast && subPage == null)
    SystemBarIcons(dark)
    KeepAlive(connected && settings.keepAlive)
    KeepScreenOn(settings.keepScreenOn && connected && subPage == null && tab != AppTab.Settings)

    val configuration = LocalConfiguration.current
    val sideways = configuration.screenWidthDp > configuration.screenHeightDp
    val backdrop = rememberLayerBackdrop()
    val pages = rememberSaveableStateHolder()
    val back = { subPage = null }
    BackHandler(subPage != null, back)

    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface)) {
        SharedTransitionLayout(Modifier.fillMaxSize()) {
            AnimatedContent(subPage, Modifier.fillMaxSize(), transitionSpec = { pageTransition() }, label = "page") { page ->
                CompositionLocalProvider(LocalSharedTransition provides this@SharedTransitionLayout, LocalPageVisibility provides this) {
                    pages.SaveableStateProvider(page?.name ?: "tabs") {
                        when (page) {
                            null -> Tabs(
                                tab, sideways,
                                // The video stays out of the glass's backdrop: a TextureView recorded into another layer may not update.
                                Modifier.then(if (tab == AppTab.Cast) Modifier else Modifier.layerBackdrop(backdrop)),
                                open = { subPage = it },
                                openPairing = { pairTarget = it; subPage = SubPage.Pair },
                                openFloating,
                            )
                            SubPage.Touchpad -> TouchpadSettings(back)
                            SubPage.Cursor -> CursorSettings(back)
                            SubPage.Cast -> CastSettings(back)
                            SubPage.Floating -> FloatingSettings(back, openFloating)
                            SubPage.Connection -> ConnectionSettings(back)
                            SubPage.Appearance -> AppearanceSettings(back)
                            SubPage.About -> AboutPage(back)
                            SubPage.Popup -> PopupComposePage(onSend = { ConnectionManager.send(listOf(it)) }, back)
                            SubPage.Pair -> PairPage(pairTarget, back)
                        }
                    }
                }
            }
        }

        AnimatedVisibility(
            subPage == null,
            // Never the input method's space: it covers the bar at the bottom rather than pushing it up into the page.
            if (sideways) {
                Modifier
                    .align(Alignment.CenterStart)
                    .windowInsetsPadding(WindowInsets.systemBars.union(WindowInsets.displayCutout))
                    .padding(start = BarMargin, top = 8.dp, bottom = 8.dp)
            } else {
                Modifier
                    .align(Alignment.BottomCenter)
                    .windowInsetsPadding(WindowInsets.systemBars.union(WindowInsets.displayCutout))
                    .padding(horizontal = 16.dp)
                    .padding(bottom = BarMargin)
            },
            enter = fadeIn(tween(250)) + tween<androidx.compose.ui.unit.IntOffset>(400, easing = EmphasizedDecelerate)
                .let { if (sideways) slideInHorizontally(it) { w -> -w } else slideInVertically(it) { h -> h } },
            exit = fadeOut(tween(150)) + tween<androidx.compose.ui.unit.IntOffset>(200, easing = EmphasizedAccelerate)
                .let { if (sideways) slideOutHorizontally(it) { w -> -w } else slideOutVertically(it) { h -> h } },
        ) {
            MouseSarTheme(dark) { LiquidNavBar(backdrop, tabs, tab, onSelect = { chosen = it }, vertical = sideways) }
        }
    }
}

/** The tab pages, each keeping its place (scrolling, typed text) while another one shows. */
@Composable
private fun Tabs(
    tab: AppTab,
    sideways: Boolean,
    modifier: Modifier,
    open: (SubPage) -> Unit,
    openPairing: (PairTarget) -> Unit,
    openFloating: () -> Unit,
) {
    val padding = pagePadding(sideways)
    val pages = rememberSaveableStateHolder()
    AnimatedContent(tab, modifier.fillMaxSize(), transitionSpec = { tabTransition(sideways) }, label = "tab") { shown ->
        pages.SaveableStateProvider(shown.name) {
            when (shown) {
                AppTab.Home -> HomePage(padding, openPairing)
                AppTab.Touchpad -> TouchpadScreen(
                    onMessages = ConnectionManager::send,
                    modifier = Modifier.fillMaxSize().padding(padding).padding(horizontal = 14.dp, vertical = 8.dp),
                )
                AppTab.Keyboard -> KeyboardScreen(
                    onMessages = ConnectionManager::send,
                    modifier = Modifier.fillMaxSize().padding(padding).padding(horizontal = 14.dp, vertical = 8.dp),
                    fullKeyboard = sideways,
                )
                AppTab.Cast -> MouseSarTheme(dark = true) {
                    if (sideways) {
                        // The picture starts beside the bar, which would otherwise cover the PC's desktop.
                        val start = padding.calculateStartPadding(LocalLayoutDirection.current)
                        Box(Modifier.fillMaxSize().background(Color.Black).padding(start = start)) {
                            CastScreen(PaddingValues(top = padding.calculateTopPadding(), bottom = padding.calculateBottomPadding()))
                        }
                    } else {
                        CastScreen(padding)
                    }
                }
                AppTab.Settings -> SettingsPage(padding, open, openFloating)
            }
        }
    }
}

/** 后台保持连接: starts the service that holds the connection (it stops by itself); asks once to show its notification. */
@Composable
private fun KeepAlive(wanted: Boolean) {
    val context = LocalContext.current
    val settings = AppSettings.get(context)
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {}
    LaunchedEffect(wanted) {
        if (!wanted) return@LaunchedEffect
        ConnectionService.start(context)
        if (Build.VERSION.SDK_INT >= 33 && !settings.askedForNotifications) {
            settings.askedForNotifications = true
            permission.launch(Manifest.permission.POST_NOTIFICATIONS)
        }
    }
}

/** The clock and the system's buttons light on a [dark] page and dark on a light one, whatever the system's own theme. */
@Composable
private fun SystemBarIcons(dark: Boolean) {
    val window = LocalActivity.current?.window ?: return
    val view = LocalView.current
    LaunchedEffect(dark) {
        WindowCompat.getInsetsController(window, view).apply {
            isAppearanceLightStatusBars = !dark
            isAppearanceLightNavigationBars = !dark
        }
    }
}

@Composable
private fun KeepScreenOn(on: Boolean) {
    val view = LocalView.current
    DisposableEffect(on) {
        view.keepScreenOn = on
        onDispose { view.keepScreenOn = false }
    }
}

/**
 * System bars and cutout plus room for the bar, at the bottom or [sideways] at the left: its size, its margin and a
 * little air. An open input method covers the bar, so then the page ends right above it. Pages must not add the input
 * method's space again.
 */
@Composable
private fun pagePadding(sideways: Boolean): PaddingValues {
    val insets = WindowInsets.systemBars.union(WindowInsets.displayCutout).asPaddingValues()
    val inputMethod = WindowInsets.ime.asPaddingValues().calculateBottomPadding()
    val direction = LocalLayoutDirection.current
    val bar = liquidBarThickness(vertical = sideways) + BarMargin
    return PaddingValues(
        start = insets.calculateStartPadding(direction) + if (sideways) bar + 8.dp else 0.dp,
        top = insets.calculateTopPadding(),
        end = insets.calculateEndPadding(direction),
        bottom = max(insets.calculateBottomPadding() + if (sideways) 0.dp else bar + 14.dp, inputMethod),
    )
}

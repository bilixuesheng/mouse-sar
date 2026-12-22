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
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.calculateEndPadding
import androidx.compose.foundation.layout.calculateStartPadding
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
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
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.max
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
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
import top.xueshg.mousesar.transfer.BrowsePage
import top.xueshg.mousesar.transfer.SendPage
import top.xueshg.mousesar.ui.liquid.liquidBarThickness

/** Space between the bar and the edge of the window it sits at (clear of the system bars and any cutout). */
private val BarMargin = 10.dp

/**
 * The app frame: the current tab's page fills the window and the liquid glass tab bar floats over its bottom, or with
 * the phone sideways over its left side. Connected, the bar offers 触控板 / 键盘 / 投屏 / 设置; otherwise 主页 / 设置.
 * Connecting jumps to the tab chosen in 连接与后台, disconnecting back to 主页. A [SubPage] covers all of it, bar included.
 * [openTab] asks for one of the pages (the 悬浮窗 handing over), [openSend] for 互传, for something another app shared.
 */
@OptIn(ExperimentalSharedTransitionApi::class)
@Composable
fun AppRoot(
    openFloating: () -> Unit,
    openTab: AppTab? = null,
    onTabOpened: () -> Unit = {},
    openSend: Boolean = false,
    onSendOpened: () -> Unit = {},
) {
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
    /** The page to go back to from [subPage] instead of the tabs. */
    var under by rememberSaveable { mutableStateOf<SubPage?>(null) }
    /** 投屏 over the whole screen, without the bar. */
    var full by rememberSaveable { mutableStateOf(false) }
    var pairTarget by remember { mutableStateOf(PairTarget()) }
    LaunchedEffect(connected) {
        if (wasConnected != connected) {
            chosen = tab
            // What was open belonged to the other state: pairing is done, or there is no 电脑端 to send a 弹窗消息 to.
            if (subPage?.container == true) subPage = null
            under = null
            full = false
            wasConnected = connected
        }
    }
    LaunchedEffect(openTab) {
        if (openTab != null) {
            if (openTab in tabs) {
                chosen = openTab
                subPage = null
                under = null
            }
            onTabOpened()
        }
    }
    LaunchedEffect(openSend) {
        if (openSend) {
            if (connected) {
                under = null
                subPage = SubPage.Send
            }
            onSendOpened()
        }
    }
    // The 投屏 page is black around the picture whatever the theme: what lies on it is always dressed for the dark.
    val dark = isDark(settings) || (tab == AppTab.Cast && subPage == null)
    val casting = tab == AppTab.Cast && subPage == null
    SystemBarIcons(dark)
    KeepAlive(connected && settings.keepAlive)
    KeepScreenOn(settings.keepScreenOn && connected && subPage == null && tab != AppTab.Settings)

    val configuration = LocalConfiguration.current
    val sideways = configuration.screenWidthDp > configuration.screenHeightDp
    val backdrop = rememberLayerBackdrop()
    val pages = rememberSaveableStateHolder()
    HideSystemBars(casting && (full || sideways))
    val back = {
        subPage = under
        under = null
    }
    BackHandler(subPage != null, back)

    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.surface)) {
        SharedTransitionLayout(Modifier.fillMaxSize()) {
            AnimatedContent(subPage, Modifier.fillMaxSize(), transitionSpec = { pageTransition() }, label = "page") { page ->
                CompositionLocalProvider(LocalSharedTransition provides this@SharedTransitionLayout, LocalPageVisibility provides this) {
                    pages.SaveableStateProvider(page?.name ?: "tabs") {
                        when (page) {
                            null -> Tabs(
                                tab, sideways, full, onFull = { full = it },
                                // The video stays out of the glass's backdrop: a TextureView recorded into another layer may not update.
                                modifier = Modifier.then(if (tab == AppTab.Cast) Modifier else Modifier.layerBackdrop(backdrop)),
                                open = { subPage = it },
                                openPairing = { pairTarget = it; subPage = SubPage.Pair },
                                openFloating = openFloating,
                            )
                            SubPage.Touchpad -> TouchpadSettings(back)
                            SubPage.Cursor -> CursorSettings(back)
                            SubPage.Cast -> CastSettings(back)
                            SubPage.Floating -> FloatingSettings(back, openFloating)
                            SubPage.Connection -> ConnectionSettings(back)
                            SubPage.Appearance -> AppearanceSettings(back)
                            SubPage.About -> AboutPage(back)
                            SubPage.Send -> SendPage(
                                onPopup = { under = SubPage.Send; subPage = SubPage.Popup },
                                onBrowse = { under = SubPage.Send; subPage = SubPage.Browse },
                                back,
                            )
                            SubPage.Browse -> BrowsePage(back)
                            SubPage.Popup -> PopupComposePage(onSend = { ConnectionManager.send(listOf(it)) }, back)
                            SubPage.Pair -> PairPage(pairTarget, back)
                        }
                    }
                }
            }
        }

        AnimatedVisibility(
            subPage == null && !(full && tab == AppTab.Cast),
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
    full: Boolean,
    onFull: (Boolean) -> Unit,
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
                AppTab.Touchpad -> ControlPage(padding, sideways, open) { TouchpadScreen(ConnectionManager::send, it) }
                AppTab.Keyboard -> ControlPage(padding, sideways, open) { KeyboardScreen(ConnectionManager::send, it, fullKeyboard = sideways) }
                AppTab.Cast -> MouseSarTheme(dark = true) {
                    CastScreen(if (full) pagePadding(sideways, bar = false) else padding, sideways, full, onFull)
                }
                AppTab.Settings -> SettingsPage(padding, open, openFloating)
            }
        }
    }
}

/** 触控板 and 键盘: the [ControlHeader] over [content]. Sideways, or with the input method open, every bit of height is needed below. */
@Composable
private fun ControlPage(padding: PaddingValues, sideways: Boolean, open: (SubPage) -> Unit, content: @Composable (Modifier) -> Unit) {
    val typing = WindowInsets.ime.asPaddingValues().calculateBottomPadding() > 0.dp
    Column(Modifier.fillMaxSize().padding(padding).padding(horizontal = 14.dp)) {
        AnimatedVisibility(!sideways && !typing) { ControlHeader(onSend = { open(SubPage.Send) }, Modifier.padding(top = 6.dp)) }
        content(Modifier.weight(1f).fillMaxWidth().padding(vertical = 8.dp))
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

/** Takes the clock and the system's buttons away; a swipe from the edge shows them for a moment. */
@Composable
private fun HideSystemBars(hidden: Boolean) {
    val window = LocalActivity.current?.window ?: return
    val view = LocalView.current
    LaunchedEffect(hidden) {
        WindowCompat.getInsetsController(window, view).apply {
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            if (hidden) hide(WindowInsetsCompat.Type.systemBars()) else show(WindowInsetsCompat.Type.systemBars())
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
 * method's space again. Without the [bar], its room is the page's.
 */
@Composable
private fun pagePadding(sideways: Boolean, bar: Boolean = true): PaddingValues {
    val insets = WindowInsets.systemBars.union(WindowInsets.displayCutout).asPaddingValues()
    val inputMethod = WindowInsets.ime.asPaddingValues().calculateBottomPadding()
    val direction = LocalLayoutDirection.current
    val room = if (bar) liquidBarThickness(vertical = sideways) + BarMargin else 0.dp
    val air = if (bar) 1 else 0
    return PaddingValues(
        start = insets.calculateStartPadding(direction) + if (sideways) room + 8.dp * air else 0.dp,
        top = insets.calculateTopPadding(),
        end = insets.calculateEndPadding(direction),
        bottom = max(insets.calculateBottomPadding() + if (sideways) 0.dp else room + 14.dp * air, inputMethod),
    )
}

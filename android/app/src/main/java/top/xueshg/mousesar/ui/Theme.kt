package top.xueshg.mousesar.ui

import android.app.UiModeManager
import android.os.Build
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.LocalActivity
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.ExperimentalMaterial3ExpressiveApi
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialExpressiveTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.MotionScheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.dynamicDarkColorScheme
import androidx.compose.material3.dynamicLightColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.platform.LocalContext
import androidx.core.graphics.drawable.toDrawable
import top.xueshg.mousesar.settings.AppSettings

private val Brand = Color(0xFF4F63E6)

/**
 * Material 3 Expressive with dynamic colour (Android 12+, unless switched off) or Mouse SAR's blue–violet, light or
 * dark as chosen in 外观 (with the system unless changed), and the expressive (springy) motion scheme.
 */
@OptIn(ExperimentalMaterial3ExpressiveApi::class)
@Composable
fun MouseSarTheme(dark: Boolean = isDark(AppSettings.get(LocalContext.current)), content: @Composable () -> Unit) {
    val context = LocalContext.current
    val settings = AppSettings.get(context)
    val scheme = when {
        settings.dynamicColor && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S -> if (dark) dynamicDarkColorScheme(context) else dynamicLightColorScheme(context)
        dark -> darkColorScheme(primary = Color(0xFFB8C3FF), secondary = Color(0xFFC6BFFF), tertiary = Color(0xFF8FD3FF))
        else -> lightColorScheme(primary = Brand, secondary = Color(0xFF6D4FD9), tertiary = Color(0xFF0E7CB5))
    }
    // In the dark, Android 16 gives cards all but the colour of the page: everything on it is one step lighter here.
    val colors = if (!dark) scheme else scheme.copy(
        surfaceContainerLow = scheme.surfaceContainer,
        surfaceContainer = scheme.surfaceContainerHigh,
        surfaceContainerHigh = scheme.surfaceContainerHighest,
    )
    MaterialExpressiveTheme(colorScheme = colors, motionScheme = MotionScheme.expressive()) {
        // Without it, texts that name no colour are black, in the dark too.
        CompositionLocalProvider(LocalContentColor provides colors.onSurface, content = content)
    }
}

/** Whether the app is dark now: as chosen in 外观, or with the system. */
@Composable
fun isDark(settings: AppSettings): Boolean = when (settings.themeMode) {
    AppSettings.THEME_LIGHT -> false
    AppSettings.THEME_DARK -> true
    else -> isSystemInDarkTheme()
}

/**
 * Tells the system what was chosen in 外观, so that what it shows itself (开屏, before the app runs) looks the same.
 * Below Android 12 there is no way to: 开屏 follows the system there.
 */
@Composable
fun TellSystemTheme(settings: AppSettings) {
    if (Build.VERSION.SDK_INT < Build.VERSION_CODES.S) return
    val context = LocalContext.current
    LaunchedEffect(settings.themeMode) {
        context.getSystemService(UiModeManager::class.java).setApplicationNightMode(
            when (settings.themeMode) {
                AppSettings.THEME_LIGHT -> UiModeManager.MODE_NIGHT_NO
                AppSettings.THEME_DARK -> UiModeManager.MODE_NIGHT_YES
                else -> UiModeManager.MODE_NIGHT_AUTO
            },
        )
    }
}

/**
 * The clock and the system's buttons light on a [dark] page and dark on a light one, whatever the system's own theme;
 * the same for what Android 9 lays behind the buttons, and for the window, which shows for a moment when it turns.
 */
@Composable
fun SystemBars(dark: Boolean) {
    val activity = LocalActivity.current as? ComponentActivity ?: return
    val page = MaterialTheme.colorScheme.surface.toArgb()
    LaunchedEffect(dark, page) {
        activity.enableEdgeToEdge(
            SystemBarStyle.auto(Color.Transparent.toArgb(), Color.Transparent.toArgb()) { dark },
            SystemBarStyle.auto(LightButtons, DarkButtons) { dark },
        )
        activity.window.setBackgroundDrawable(page.toDrawable())
    }
}

// What enableEdgeToEdge lays behind the buttons by default; it keeps them to itself.
private val LightButtons = Color(0xE6FFFFFF).toArgb()
private val DarkButtons = Color(0x801B1B1B).toArgb()

/** Whether the system can make a colour scheme from the wallpaper. */
fun hasDynamicColor(): Boolean = Build.VERSION.SDK_INT >= Build.VERSION_CODES.S

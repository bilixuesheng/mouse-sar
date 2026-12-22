package top.xueshg.mousesar.ui

import android.os.Build
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.ExperimentalMaterial3ExpressiveApi
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialExpressiveTheme
import androidx.compose.material3.MotionScheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.dynamicDarkColorScheme
import androidx.compose.material3.dynamicLightColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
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
    val colors = when {
        settings.dynamicColor && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S -> if (dark) dynamicDarkColorScheme(context) else dynamicLightColorScheme(context)
        dark -> darkColorScheme(primary = Color(0xFFB8C3FF), secondary = Color(0xFFC6BFFF), tertiary = Color(0xFF8FD3FF))
        else -> lightColorScheme(primary = Brand, secondary = Color(0xFF6D4FD9), tertiary = Color(0xFF0E7CB5))
    }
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

/** Whether the system can make a colour scheme from the wallpaper. */
fun hasDynamicColor(): Boolean = Build.VERSION.SDK_INT >= Build.VERSION_CODES.S

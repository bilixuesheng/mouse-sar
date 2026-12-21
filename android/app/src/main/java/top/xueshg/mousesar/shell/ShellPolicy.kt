package top.xueshg.mousesar.shell

/** The bottom bar's tabs, in bar order. */
enum class AppTab(val label: String) {
    Home("主页"),
    Touchpad("触控板"),
    Keyboard("键盘"),
    Cast("投屏"),
    Settings("设置"),
}

/** Connected: everything; otherwise only 主页 and 设置 (the 模式 need a 电脑端). */
fun visibleTabs(connected: Boolean): List<AppTab> =
    if (connected) AppTab.entries else listOf(AppTab.Home, AppTab.Settings)

/** 光标模式: how 手机端 input lands on the 电脑端. */
enum class CursorMode(val label: String) {
    Takeover("接管光标"),
    Independent("独立光标");

    fun toggled(): CursorMode = if (this == Takeover) Independent else Takeover
}

enum class NavBarPlacement { Bottom, Start }

/**
 * How the glass bar is drawn: Liquid (blur plus lens refraction, Android 13+), Blur (Android 12), or Translucent
 * (Android 9–11, no RenderEffect: a plain tinted capsule).
 */
enum class GlassStyle { Liquid, Blur, Translucent }

/** Landscape (wider than tall) puts the bar vertically on the left; otherwise it sits at the bottom. */
fun navBarPlacement(widthPx: Int, heightPx: Int): NavBarPlacement =
    if (widthPx > heightPx) NavBarPlacement.Start else NavBarPlacement.Bottom

fun glassStyle(sdkInt: Int): GlassStyle = when {
    sdkInt >= 33 -> GlassStyle.Liquid
    sdkInt >= 31 -> GlassStyle.Blur
    else -> GlassStyle.Translucent
}

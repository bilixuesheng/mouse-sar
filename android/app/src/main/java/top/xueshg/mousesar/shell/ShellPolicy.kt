package top.xueshg.mousesar.shell

/** The bottom bar's tabs, in bar order. */
enum class AppTab(val label: String) {
    Home("主页"),
    Touchpad("触控板"),
    Keyboard("键盘"),
    Cast("投屏"),
    Settings("设置"),
}

/**
 * Connected: the 模式 and 设置, no 主页 (the connected 电脑端 is managed from the top of 设置). Otherwise 主页 (pairing
 * and connecting) and 设置.
 */
fun visibleTabs(connected: Boolean): List<AppTab> =
    if (connected) listOf(AppTab.Touchpad, AppTab.Keyboard, AppTab.Cast, AppTab.Settings) else listOf(AppTab.Home, AppTab.Settings)

/** 光标模式: how 手机端 input lands on the 电脑端. */
enum class CursorMode(val label: String) {
    Takeover("接管光标"),
    Independent("独立光标");

    fun toggled(): CursorMode = if (this == Takeover) Independent else Takeover
}

/**
 * How opaque the liquid glass bar's tint is. Android 12+ blur what is behind the glass, so a light tint keeps it
 * glassy; Android 9–11 have no blur, so the tint has to carry the bar on its own and keep the icons readable.
 */
fun glassTintAlpha(sdkInt: Int): Float = if (sdkInt >= 31) 0.55f else 0.9f

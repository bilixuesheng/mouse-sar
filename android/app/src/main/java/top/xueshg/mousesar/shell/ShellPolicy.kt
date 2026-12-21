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

/** Whether the tab bar is liquid glass: only where the system can blur (Android 12+); below, a plain tinted capsule. */
fun hasLiquidGlass(sdkInt: Int): Boolean = sdkInt >= 31

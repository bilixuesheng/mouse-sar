package top.xueshg.mousesar.shell

/** The three top-level 模式 of the 控制页, in nav bar order. */
enum class ControlMode(val label: String) {
    Touchpad("触控板"),
    Keyboard("键盘"),
    Screen("投屏"),
}

/** 光标模式: how 手机端 input lands on the 电脑端. Independent of [ControlMode]. */
enum class CursorMode(val label: String) {
    Takeover("接管光标"),
    Independent("独立光标");

    fun toggled(): CursorMode = if (this == Takeover) Independent else Takeover
}

enum class NavBarPlacement { Bottom, Start }

enum class GlassStyle { Blur, Translucent }

/** Landscape (wider than tall) puts the nav bar vertically on the left; otherwise it sits at the bottom. */
fun navBarPlacement(widthPx: Int, heightPx: Int): NavBarPlacement =
    if (widthPx > heightPx) NavBarPlacement.Start else NavBarPlacement.Bottom

/** Real backdrop blur on Android 13 (API 33) and above; plain translucency below. */
fun glassStyle(sdkInt: Int): GlassStyle = if (sdkInt >= 33) GlassStyle.Blur else GlassStyle.Translucent

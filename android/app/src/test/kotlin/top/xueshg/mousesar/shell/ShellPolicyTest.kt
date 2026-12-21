package top.xueshg.mousesar.shell

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class ShellPolicyTest {
    @Test
    fun `nav bar sits at the bottom in portrait`() {
        assertEquals(NavBarPlacement.Bottom, navBarPlacement(widthPx = 1080, heightPx = 2400))
    }

    @Test
    fun `nav bar moves to the left side in landscape`() {
        assertEquals(NavBarPlacement.Start, navBarPlacement(widthPx = 2400, heightPx = 1080))
    }

    @Test
    fun `a square window keeps the bottom bar`() {
        assertEquals(NavBarPlacement.Bottom, navBarPlacement(widthPx = 1500, heightPx = 1500))
    }

    @Test
    fun `glass gets lens refraction on Android 13, blur on 12, and is a plain tint below`() {
        assertEquals(GlassStyle.Liquid, glassStyle(sdkInt = 33))
        assertEquals(GlassStyle.Liquid, glassStyle(sdkInt = 36))
        assertEquals(GlassStyle.Blur, glassStyle(sdkInt = 31))
        assertEquals(GlassStyle.Translucent, glassStyle(sdkInt = 30))
        assertEquals(GlassStyle.Translucent, glassStyle(sdkInt = 28))
    }

    @Test
    fun `tabs are listed in bar order with Chinese labels`() {
        assertEquals(listOf("主页", "触控板", "键盘", "投屏", "设置"), AppTab.entries.map { it.label })
    }

    @Test
    fun `without a connection only home and settings are offered`() {
        assertEquals(listOf(AppTab.Home, AppTab.Settings), visibleTabs(connected = false))
        assertEquals(AppTab.entries, visibleTabs(connected = true))
    }

    @Test
    fun `cursor mode toggles between takeover and independent`() {
        assertEquals(CursorMode.Independent, CursorMode.Takeover.toggled())
        assertEquals(CursorMode.Takeover, CursorMode.Independent.toggled())
        assertEquals(listOf("接管光标", "独立光标"), CursorMode.entries.map { it.label })
    }
}

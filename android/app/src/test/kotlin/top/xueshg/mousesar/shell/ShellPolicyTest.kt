package top.xueshg.mousesar.shell

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class ShellPolicyTest {
    @Test
    fun `glass tint stays light where the system blurs behind it and nearly opaque on Android 9 to 11`() {
        assertEquals(0.55f, glassTintAlpha(sdkInt = 31))
        assertEquals(0.55f, glassTintAlpha(sdkInt = 36))
        assertEquals(0.9f, glassTintAlpha(sdkInt = 30))
        assertEquals(0.9f, glassTintAlpha(sdkInt = 28))
    }

    @Test
    fun `tabs are listed in bar order with Chinese labels`() {
        assertEquals(listOf("主页", "触控板", "键盘", "投屏", "设置"), AppTab.entries.map { it.label })
    }

    @Test
    fun `without a connection only home and settings are offered, connected everything but home`() {
        assertEquals(listOf(AppTab.Home, AppTab.Settings), visibleTabs(connected = false))
        assertEquals(listOf(AppTab.Touchpad, AppTab.Keyboard, AppTab.Cast, AppTab.Settings), visibleTabs(connected = true))
    }

    @Test
    fun `cursor mode toggles between takeover and independent`() {
        assertEquals(CursorMode.Independent, CursorMode.Takeover.toggled())
        assertEquals(CursorMode.Takeover, CursorMode.Independent.toggled())
        assertEquals(listOf("接管光标", "独立光标"), CursorMode.entries.map { it.label })
    }
}

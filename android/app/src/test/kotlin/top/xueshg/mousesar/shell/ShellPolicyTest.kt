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
    fun `Android 13 and above get real blur`() {
        assertEquals(GlassStyle.Blur, glassStyle(sdkInt = 33))
        assertEquals(GlassStyle.Blur, glassStyle(sdkInt = 36))
    }

    @Test
    fun `below Android 13 glass falls back to translucent`() {
        assertEquals(GlassStyle.Translucent, glassStyle(sdkInt = 32))
        assertEquals(GlassStyle.Translucent, glassStyle(sdkInt = 28))
    }

    @Test
    fun `modes are listed in nav bar order with Chinese labels`() {
        assertEquals(listOf("触控板", "键盘", "投屏"), ControlMode.entries.map { it.label })
    }

    @Test
    fun `cursor mode toggles between takeover and independent`() {
        assertEquals(CursorMode.Independent, CursorMode.Takeover.toggled())
        assertEquals(CursorMode.Takeover, CursorMode.Independent.toggled())
        assertEquals(listOf("接管光标", "独立光标"), CursorMode.entries.map { it.label })
    }
}

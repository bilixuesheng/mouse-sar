package top.xueshg.mousesar.ui

import org.junit.Assert.assertEquals
import org.junit.Test
import top.xueshg.mousesar.ui.liquid.accentShare

class AccentShareTest {
    @Test
    fun `the tab in the middle of the bubble has the accent colour, the others their own`() {
        assertEquals(listOf(0f, 1f, 0f), (0..2).map { accentShare(1f, it) })
    }

    @Test
    fun `both tabs have it while the bubble is between them`() {
        assertEquals(listOf(0f, 1f, 1f), (0..2).map { accentShare(1.5f, it) })
    }

    @Test
    fun `a tab that only the edge of the bubble reaches keeps its colour`() {
        assertEquals(0f, accentShare(0.1f, 1), 0f)
        assertEquals(0f, accentShare(1.9f, 1), 0f)
    }
}

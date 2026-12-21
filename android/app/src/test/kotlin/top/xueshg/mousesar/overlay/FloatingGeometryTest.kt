package top.xueshg.mousesar.overlay

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class FloatingGeometryTest {
    private val geometry = FloatingGeometry(screenWidth = 1080, screenHeight = 2400, minWidth = 400, minHeight = 300)
    private val window = WindowRect(300, 500, 600, 700)

    @Test
    fun `dragging the right edge widens the window and keeps its left edge`() {
        assertEquals(WindowRect(300, 500, 700, 700), geometry.resize(window, ResizeEdge.Right, 100f, 40f))
    }

    @Test
    fun `dragging the left edge moves the left edge only`() {
        assertEquals(WindowRect(250, 500, 650, 700), geometry.resize(window, ResizeEdge.Left, -50f, 0f))
    }

    @Test
    fun `dragging the bottom right corner changes both width and height`() {
        assertEquals(WindowRect(300, 500, 650, 760), geometry.resize(window, ResizeEdge.BottomRight, 50f, 60f))
    }

    @Test
    fun `the window never shrinks below the minimum size`() {
        assertEquals(WindowRect(500, 500, 400, 300), geometry.resize(window, ResizeEdge.BottomLeft, 900f, -900f))
        assertEquals(WindowRect(300, 500, 400, 700), geometry.resize(window, ResizeEdge.Right, -900f, 0f))
    }

    @Test
    fun `the window never grows past the screen`() {
        assertEquals(WindowRect(300, 500, 780, 1900), geometry.resize(window, ResizeEdge.BottomRight, 5000f, 5000f))
        assertEquals(WindowRect(0, 500, 900, 700), geometry.resize(window, ResizeEdge.Left, -5000f, 0f))
    }

    @Test
    fun `moving keeps the whole window on screen`() {
        assertEquals(WindowRect(350, 480, 600, 700), geometry.move(window, 50f, -20f))
        assertEquals(WindowRect(480, 0, 600, 700), geometry.move(window, 5000f, -5000f))
    }

    @Test
    fun `the collapsed ball parks at the nearer side edge`() {
        assertEquals(0 to 950, geometry.parkBall(centerX = 400, centerY = 1000, size = 100))
        assertEquals(980 to 2300, geometry.parkBall(centerX = 700, centerY = 2399, size = 100))
    }

    @Test
    fun `a remembered window from a bigger screen is fitted to this one`() {
        val restored = geometry.restore(WindowRect(2000, 3000, 1500, 2600))

        assertEquals(WindowRect(0, 0, 1080, 2400), restored)
    }

    @Test
    fun `the first window fits on screen and respects the minimum`() {
        val first = geometry.initial()

        assertTrue(first.width >= 400 && first.height >= 300)
        assertTrue(first.x >= 0 && first.x + first.width <= 1080 && first.y >= 0 && first.y + first.height <= 2400)
    }
}

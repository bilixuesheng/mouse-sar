package top.xueshg.mousesar.core.cast

import org.junit.jupiter.api.Assertions.assertArrayEquals
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.DynamicTest
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.TestFactory
import top.xueshg.mousesar.core.pairing.hexToBytes
import java.io.ByteArrayInputStream
import java.io.File

class CastTest {
    @TestFactory
    fun `video packets match the samples both ways`() = File(System.getProperty("mousesar.videoSamples")).readLines()
        .filter { it.isNotBlank() && !it.startsWith("#") }
        .map { line ->
            val (sample, hex) = line.split("|").map { it.trim() }
            DynamicTest.dynamicTest(sample) {
                val tokens = sample.split(" ")
                val f = tokens.drop(1).associate { it.substringBefore("=") to it.substringAfter("=") }
                val packet = if (tokens[0] == "VideoFormat") {
                    VideoFormat(f.getValue("width").toInt(), f.getValue("height").toInt())
                } else {
                    VideoFrame(f.getValue("keyframe").toBooleanStrict(), f.getValue("pts").toLong(), f.getValue("data").hexToBytes())
                }
                val bytes = hex.replace(" ", "").lowercase().hexToBytes()
                assertArrayEquals(bytes, VideoPackets.encode(packet))
                assertEquals(packet, VideoPackets.read(ByteArrayInputStream(bytes)))
            }
        }

    @Test
    fun `parameter sets come out of a keyframe with start codes, whatever start code length was used`() {
        val sps = byteArrayOf(0x67, 0x64, 0x00, 0x28)
        val pps = byteArrayOf(0x68, 0xEE.toByte(), 0x3C)
        val idr = byteArrayOf(0x65, 0x11, 0x22)
        val au = byteArrayOf(0, 0, 0, 1) + sps + byteArrayOf(0, 0, 1) + pps + byteArrayOf(0, 0, 0, 1) + idr

        val (csd0, csd1) = H264.parameterSets(au)!!

        assertArrayEquals(byteArrayOf(0, 0, 0, 1) + sps, csd0)
        assertArrayEquals(byteArrayOf(0, 0, 0, 1) + pps, csd1)
        assertEquals(3, H264.nalUnits(au).size)
    }

    @Test
    fun `a delta frame has no parameter sets`() {
        assertNull(H264.parameterSets(byteArrayOf(0, 0, 0, 1, 0x41, 0x9A.toByte(), 0x02)))
    }

    // A 2000x1000 view showing a 1920x1080 picture: fitted it is 1777.8 x 1000, centred.
    private val view = 2000f to 1000f
    private val picture = 1920f to 1080f

    private fun PictureTransform.at(x: Float, y: Float) = toPicture(x, y, view.first, view.second, picture.first, picture.second)

    private fun assertNear(expected: Pair<Float, Float>, actual: Pair<Float, Float>?) {
        requireNotNull(actual)
        assertEquals(expected.first, actual.first, 0.001f)
        assertEquals(expected.second, actual.second, 0.001f)
    }

    @Test
    fun `the fitted picture maps view points to picture fractions and letterbox points to nothing`() {
        val fitted = PictureTransform()

        assertNear(0.5f to 0.5f, fitted.at(1000f, 500f))
        assertNear(0f to 0f, fitted.at(1000f - 1777.7778f / 2 + 0.5f, 0.5f))
        assertNull(fitted.at(50f, 500f))
    }

    @Test
    fun `zooming keeps the point under the fingers in place`() {
        val zoomed = PictureTransform().gesture(1400f, 300f, 2f, 0f, 0f, view.first, view.second, picture.first, picture.second)

        assertEquals(2f, zoomed.scale)
        assertNear(PictureTransform().at(1400f, 300f)!!, zoomed.at(1400f, 300f))
    }

    @Test
    fun `panning moves the picture but never past its edge`() {
        val zoomed = PictureTransform().gesture(1000f, 500f, 2f, 0f, 0f, view.first, view.second, picture.first, picture.second)
        val panned = zoomed.gesture(1000f, 500f, 1f, 10_000f, 0f, view.first, view.second, picture.first, picture.second)

        val rect = panned.pictureRect(view.first, view.second, picture.first, picture.second)
        assertEquals(0f, rect[0], 0.01f) // left edge pinned to the view's left edge
        assertNear(0f to 0.5f, panned.at(0.5f, 500f))
        assertNear(0.5f to 0.5f, panned.at(1777.7778f, 500f)) // twice as wide: the view's right edge shows the middle
    }

    @Test
    fun `zoom stays between one and the maximum`() {
        val t = PictureTransform()
        assertEquals(1f, t.gesture(0f, 0f, 0.2f, 0f, 0f, 100f, 100f, 100f, 100f).scale)
        assertEquals(PictureTransform.MAX_SCALE, t.gesture(0f, 0f, 50f, 0f, 0f, 100f, 100f, 100f, 100f).scale)
        assertEquals(0.5f, t.gesture(0f, 0f, 1f, 30f, 30f, 100f, 100f, 100f, 100f).focusX) // unzoomed: nothing to pan
    }

    @Test
    fun `the focus is in the middle of the view, whatever its size, except near the picture's edges`() {
        for ((w, h) in listOf(1000f to 2000f, 1000f to 600f, 2000f to 300f)) {
            val cover = PictureTransform.coverScale(w, h, picture.first, picture.second)
            val rect = PictureTransform(cover * 1.5f, 0.45f, 0.55f).pictureRect(w, h, picture.first, picture.second)
            assertEquals(w / 2, rect[0] + 0.45f * rect[2], 0.01f)
            assertEquals(h / 2, rect[1] + 0.55f * rect[3], 0.01f)
        }
        val corner = PictureTransform(3f, 0f, 1f).pictureRect(view.first, view.second, picture.first, picture.second)
        assertEquals(0f, corner[0], 0.01f)
        assertEquals(view.second, corner[1] + corner[3], 0.01f)
    }

    @Test
    fun `at the cover scale the picture leaves no gap`() {
        for ((w, h) in listOf(1000f to 700f, 2000f to 300f, 500f to 2000f)) {
            val rect = PictureTransform(PictureTransform.coverScale(w, h, picture.first, picture.second), 0.1f, 0.9f)
                .pictureRect(w, h, picture.first, picture.second)
            assertTrue(rect[0] <= 0.01f && rect[1] <= 0.01f && rect[0] + rect[2] >= w - 0.01f && rect[1] + rect[3] >= h - 0.01f)
        }
    }
}

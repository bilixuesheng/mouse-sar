package top.xueshg.mousesar.cast

import android.graphics.SurfaceTexture
import android.view.Surface
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import top.xueshg.mousesar.core.cast.VideoFormat
import top.xueshg.mousesar.core.cast.VideoFrame
import java.util.concurrent.atomic.AtomicInteger

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class H264DecoderTest {
    private val key = byteArrayOf(0, 0, 0, 1, 0x67, 1, 0, 0, 0, 1, 0x68, 2, 0, 0, 0, 1, 0x65, 3)
    private val delta = byteArrayOf(0, 0, 0, 1, 0x41, 4)

    /** The 电脑端 counts on it: one report too few, and it waits for a picture that never comes. */
    @Test
    fun `every picture is reported once, whatever becomes of it`() {
        val taken = AtomicInteger()
        val decoder = H264Decoder(Surface(SurfaceTexture(0)), 60, needKeyframe = {}, taken = { taken.incrementAndGet() }, shown = {})

        decoder.submit(VideoFrame(false, 0, delta)) // nothing to decode it with yet
        decoder.reset(VideoFormat(640, 360))
        decoder.submit(VideoFrame(true, 1, key))
        for (i in 2..80) decoder.submit(VideoFrame(false, i.toLong(), delta)) // more than it has buffers for
        decoder.simplify()
        decoder.submit(VideoFrame(false, 81, delta)) // until the next keyframe
        decoder.submit(VideoFrame(true, 82, key))
        decoder.reset(VideoFormat(320, 180))
        decoder.release()

        val until = System.currentTimeMillis() + 5_000
        while (taken.get() < 83 && System.currentTimeMillis() < until) Thread.sleep(10)
        Thread.sleep(100)
        assertEquals(83, taken.get())
    }

    @Test
    fun `each maker's decoders get their own low latency settings`() {
        assertTrue("vendor.qti-ext-dec-low-latency.enable" in H264Decoder.lowLatencyKeys("c2.qti.avc.decoder"))
        assertTrue("vendor.qti-ext-dec-low-latency.enable" in H264Decoder.lowLatencyKeys("OMX.qcom.video.decoder.avc"))
        assertTrue("vdec-lowlatency" in H264Decoder.lowLatencyKeys("OMX.MTK.VIDEO.DECODER.AVC"))
        assertEquals(emptyMap<String, Int>(), H264Decoder.lowLatencyKeys("c2.android.avc.decoder"))
    }
}

package top.xueshg.mousesar.cast

import android.media.MediaCodec
import android.media.MediaCodecInfo.CodecCapabilities
import android.media.MediaCodecList
import android.media.MediaFormat
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import android.os.Process
import android.os.SystemClock
import android.view.Surface
import top.xueshg.mousesar.core.cast.H264
import top.xueshg.mousesar.core.cast.VideoFormat
import top.xueshg.mousesar.core.cast.VideoFrame
import java.nio.ByteBuffer
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlin.math.max

/**
 * MediaCodec H.264 decoding in asynchronous mode on its own thread. Configured from the first keyframe after each
 * [reset] (its SPS and PPS); every decoded frame is shown at once, for the lowest latency. After an error it starts
 * over from the next keyframe, which it asks for with [needKeyframe], in a simpler [Way].
 *
 * [taken] is called once for every frame, in order: when it goes to the decoder, or is let go. The 电脑端 goes by that,
 * so a phone that decodes slower than pictures come gets fewer of them instead of ever older ones. About [fps] of them
 * come in a second. [shown] is called for every one that goes to the screen.
 */
internal class H264Decoder(
    private val surface: Surface,
    private val fps: Int,
    private val needKeyframe: () -> Unit,
    private val taken: () -> Unit,
    private val shown: (ptsMicros: Long) -> Unit,
) {
    /** How to decode, from the quickest to the one that is the same on every phone. */
    private enum class Way {
        /** The decoder meant for low latency, if there is one, with whatever makes this maker's decoders quick. */
        Tuned,
        Plain,

        /** Android's own decoder, without the phone's hardware. */
        Software,
    }

    private val thread = HandlerThread("Mouse SAR decoder", Process.THREAD_PRIORITY_DISPLAY).apply { start() }
    private val handler = Handler(thread.looper)
    private val released = CountDownLatch(1)
    private var codec: MediaCodec? = null
    private var format: VideoFormat? = null
    private var way = Way.Tuned
    private val freeInputs = ArrayDeque<Int>()
    private val pending = ArrayDeque<VideoFrame>()

    private var fed = 0

    /**
     * When the current decoder should have shown something: the time (uptime) it was handed enough pictures for one to
     * come out, or 0 while it is still being set up, which takes some phones seconds.
     */
    @Volatile
    var workingSince = 0L
        private set

    /** What went wrong last, for the user to pass on. */
    @Volatile
    var lastError: String? = null
        private set

    fun reset(newFormat: VideoFormat) = handler.post {
        stopCodec()
        format = newFormat
    }

    fun submit(frame: VideoFrame) = handler.post {
        if (codec == null && !configure(frame)) return@post taken()
        pending.addLast(frame)
        // Far behind (the phone was busy): skip ahead to the newest keyframe rather than replay seconds of video.
        if (pending.size > MAX_PENDING) {
            val lastKey = pending.indexOfLast { it.keyframe }
            if (lastKey > 0) repeat(lastKey) { pending.removeFirst(); taken() }
        }
        feed()
    }

    /** Nothing is to be seen: goes on in the next simpler way from the next keyframe on, if there is one. */
    fun simplify() = handler.post {
        if (way == Way.Software) return@post
        way = way.simpler()
        restart()
    }

    private fun Way.simpler() = if (this == Way.Tuned) Way.Plain else Way.Software

    /** The next stream is on its way: the clock of [workingSince] starts again with it. */
    fun expectNew() = handler.post { fed = 0; workingSince = 0 }

    fun release() {
        handler.post {
            stopCodec()
            released.countDown()
            thread.quitSafely()
        }
    }

    /** Until [release] is done and the surface no longer used, or it has taken [millis]. */
    fun awaitRelease(millis: Long) {
        released.await(millis, TimeUnit.MILLISECONDS)
    }

    private fun restart() {
        stopCodec()
        needKeyframe()
    }

    private fun configure(frame: VideoFrame): Boolean {
        val size = format ?: return false
        // Start from the first access unit that carries SPS and PPS (the 电脑端 puts them on every keyframe).
        val (csd0, csd1) = H264.parameterSets(frame.data) ?: return false
        val mediaFormat = MediaFormat.createVideoFormat(MediaFormat.MIMETYPE_VIDEO_AVC, size.width, size.height).apply {
            setByteBuffer("csd-0", ByteBuffer.wrap(csd0))
            setByteBuffer("csd-1", ByteBuffer.wrap(csd1))
            setInteger(MediaFormat.KEY_PRIORITY, 0) // realtime
            if (Build.VERSION.SDK_INT >= 30) setInteger(MediaFormat.KEY_LOW_LATENCY, 1)
            setInteger(MediaFormat.KEY_MAX_INPUT_SIZE, size.width * size.height)
        }
        return try {
            codec = create(size).apply {
                if (way == Way.Tuned) {
                    // Otherwise some run at the lowest speed that is just enough, and take that much longer per picture.
                    // Ready for twice as many as come, each takes half as long.
                    mediaFormat.setInteger(MediaFormat.KEY_OPERATING_RATE, max(MIN_OPERATING_RATE, 2 * fps))
                    lowLatencyKeys(name).forEach { (key, value) -> mediaFormat.setInteger(key, value) }
                }
                setCallback(callback, handler)
                configure(mediaFormat, surface, null, 0)
                start()
            }
            true
        } catch (e: Exception) { // whatever this phone's decoder throws
            fail(e)
            false
        }
    }

    private fun create(size: VideoFormat): MediaCodec {
        val name = when (way) {
            Way.Tuned -> quickDecoder(size)
            Way.Plain -> null
            Way.Software -> softwareDecoder()
        }
        return if (name != null) MediaCodec.createByCodecName(name) else MediaCodec.createDecoderByType(MediaFormat.MIMETYPE_VIDEO_AVC)
    }

    private fun fail(e: Exception) {
        lastError = (e as? MediaCodec.CodecException)?.diagnosticInfo ?: e.message ?: e.javaClass.simpleName
        way = way.simpler()
        restart()
    }

    private val callback = object : MediaCodec.Callback() {
        override fun onInputBufferAvailable(codec: MediaCodec, index: Int) {
            if (codec !== this@H264Decoder.codec) return
            freeInputs.addLast(index)
            feed()
        }

        override fun onOutputBufferAvailable(codec: MediaCodec, index: Int, info: MediaCodec.BufferInfo) {
            if (codec !== this@H264Decoder.codec) return
            // "To be shown now": when two are ready for the same refresh of the screen, the older one is left out. Without
            // a time both would be shown, one after the other, and everything after them one refresh later than it could.
            runCatching { codec.releaseOutputBuffer(index, System.nanoTime()) }.onSuccess { shown(info.presentationTimeUs) }
        }

        override fun onError(codec: MediaCodec, e: MediaCodec.CodecException) {
            if (codec === this@H264Decoder.codec) fail(e)
        }

        override fun onOutputFormatChanged(codec: MediaCodec, format: MediaFormat) = Unit
    }

    private fun feed() {
        val c = codec ?: return
        while (freeInputs.isNotEmpty() && pending.isNotEmpty()) {
            val index = freeInputs.removeFirst()
            val frame = pending.removeFirst()
            taken()
            try {
                val buffer = c.getInputBuffer(index) ?: continue
                buffer.clear()
                if (frame.data.size > buffer.capacity()) {
                    c.queueInputBuffer(index, 0, 0, frame.ptsMicros, 0)
                    continue
                }
                buffer.put(frame.data)
                c.queueInputBuffer(index, 0, frame.data.size, frame.ptsMicros, if (frame.keyframe) MediaCodec.BUFFER_FLAG_KEY_FRAME else 0)
                if (++fed == ENOUGH_FRAMES) workingSince = SystemClock.uptimeMillis()
            } catch (e: IllegalStateException) {
                fail(e)
                return
            }
        }
    }

    private fun stopCodec() {
        codec?.let { runCatching { it.stop() }; runCatching { it.release() } }
        codec = null
        fed = 0
        workingSince = 0
        freeInputs.clear()
        repeat(pending.size) { taken() }
        pending.clear()
    }

    internal companion object {
        private const val MAX_PENDING = 30

        private const val MIN_OPERATING_RATE = 120

        /** A decoder may hold a few pictures back before the first one comes out. */
        private const val ENOUGH_FRAMES = 6

        /**
         * What makes a decoder give out each picture at once instead of holding some back. Android has a setting for
         * that only since version 11, and many decoders still only know their maker's own.
         */
        fun lowLatencyKeys(decoder: String): Map<String, Int> {
            val name = decoder.lowercase()
            fun by(maker: String) = name.startsWith("omx.$maker") || name.startsWith("c2.$maker")
            return when {
                by("qcom") || by("qti") ->
                    mapOf("vendor.qti-ext-dec-low-latency.enable" to 1, "vendor.qti-ext-dec-picture-order.enable" to 1)
                by("hisi") -> mapOf(
                    "vendor.hisi-ext-low-latency-video-dec.video-scene-for-low-latency-req" to 1,
                    "vendor.hisi-ext-low-latency-video-dec.video-scene-for-low-latency-rdy" to -1,
                )
                by("exynos") -> mapOf("vendor.rtc-ext-dec-low-latency.enable" to 1)
                by("mtk") -> mapOf("vdec-lowlatency" to 1)
                else -> emptyMap()
            }
        }

        private fun decoders() = MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos
            .filter { !it.isEncoder && it.supportedTypes.any { type -> type.equals(MediaFormat.MIMETYPE_VIDEO_AVC, ignoreCase = true) } }

        /** Some phones have a second hardware decoder for low latency, and list the ordinary one first. */
        private fun quickDecoder(size: VideoFormat): String? {
            if (Build.VERSION.SDK_INT < 30) return null
            return decoders().firstOrNull {
                val can = it.getCapabilitiesForType(MediaFormat.MIMETYPE_VIDEO_AVC)
                it.isHardwareAccelerated && can.isFeatureSupported(CodecCapabilities.FEATURE_LowLatency) &&
                    can.videoCapabilities?.isSizeSupported(size.width, size.height) == true
            }?.name
        }

        /** Android's own decoder ("c2.android.*", before Android 10 "OMX.google.*"). */
        private fun softwareDecoder(): String? =
            decoders().map { it.name }.firstOrNull { it.startsWith("c2.android.") || it.startsWith("OMX.google.") }
    }
}

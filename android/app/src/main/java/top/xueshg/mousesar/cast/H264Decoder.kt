package top.xueshg.mousesar.cast

import android.media.MediaCodec
import android.media.MediaCodecList
import android.media.MediaFormat
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import android.os.SystemClock
import android.view.Surface
import top.xueshg.mousesar.core.cast.H264
import top.xueshg.mousesar.core.cast.VideoFormat
import top.xueshg.mousesar.core.cast.VideoFrame
import java.nio.ByteBuffer

/**
 * MediaCodec H.264 decoding in asynchronous mode on its own thread. Configured from the first keyframe after each
 * [reset] (its SPS and PPS); every decoded frame is shown at once, for the lowest latency. After an error it starts
 * over from the next keyframe, which it asks for with [needKeyframe].
 */
internal class H264Decoder(private val surface: Surface, private val needKeyframe: () -> Unit) {
    private val thread = HandlerThread("Mouse SAR decoder").apply { start() }
    private val handler = Handler(thread.looper)
    private var codec: MediaCodec? = null
    private var format: VideoFormat? = null
    private var software = false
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
        if (codec == null && !configure(frame)) return@post
        pending.addLast(frame)
        // Far behind (the phone was busy): skip ahead to the newest keyframe rather than replay seconds of video.
        if (pending.size > MAX_PENDING) {
            val lastKey = pending.indexOfLast { it.keyframe }
            if (lastKey > 0) repeat(lastKey) { pending.removeFirst() }
        }
        feed()
    }

    /** Uses the phone's software decoder from the next keyframe on: slower, but it is the same on every phone. */
    fun useSoftware() = handler.post {
        if (software) return@post
        software = true
        restart()
    }

    /** The next stream is on its way: the clock of [workingSince] starts again with it. */
    fun expectNew() = handler.post { fed = 0; workingSince = 0 }

    fun release() = handler.post {
        stopCodec()
        thread.quitSafely()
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
            codec = create().apply {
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

    private fun create(): MediaCodec {
        val name = if (software) softwareDecoder() else null
        return if (name != null) MediaCodec.createByCodecName(name) else MediaCodec.createDecoderByType(MediaFormat.MIMETYPE_VIDEO_AVC)
    }

    /** After a failure: the software decoder, unless that is what failed. */
    private fun fail(e: Exception) {
        lastError = (e as? MediaCodec.CodecException)?.diagnosticInfo ?: e.message ?: e.javaClass.simpleName
        software = true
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
            runCatching { codec.releaseOutputBuffer(index, true) }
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
        pending.clear()
    }

    private companion object {
        const val MAX_PENDING = 30

        /** A decoder may hold a few pictures back before the first one comes out. */
        const val ENOUGH_FRAMES = 6

        /** Android's own decoder ("c2.android.*", before Android 10 "OMX.google.*"). */
        fun softwareDecoder(): String? = MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos
            .filter { !it.isEncoder && it.supportedTypes.any { type -> type.equals(MediaFormat.MIMETYPE_VIDEO_AVC, ignoreCase = true) } }
            .map { it.name }
            .firstOrNull { it.startsWith("c2.android.") || it.startsWith("OMX.google.") }
    }
}

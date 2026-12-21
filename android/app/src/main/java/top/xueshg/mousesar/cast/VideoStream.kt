package top.xueshg.mousesar.cast

import android.media.MediaCodec
import android.media.MediaFormat
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import android.view.Surface
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import top.xueshg.mousesar.connection.PcConnection
import top.xueshg.mousesar.core.cast.H264
import top.xueshg.mousesar.core.cast.VideoFormat
import top.xueshg.mousesar.core.cast.VideoFrame
import top.xueshg.mousesar.core.cast.VideoPackets
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import top.xueshg.mousesar.core.protocol.VideoHello
import java.io.BufferedInputStream
import java.io.IOException
import java.nio.ByteBuffer
import javax.net.ssl.SSLSocket

/**
 * The 投屏 video connection: a second TLS connection to the 电脑端, separate from the control one so video never
 * delays input. Decodes the H.264 stream with MediaCodec straight onto [surface].
 */
class VideoStream(
    private val surface: Surface,
    private val onFormat: (width: Int, height: Int) -> Unit,
    private val onEnded: (error: String?) -> Unit,
) {
    @Volatile
    private var socket: SSLSocket? = null
    private var job: Job? = null
    private val decoder = H264Decoder(surface)

    fun start(scope: CoroutineScope, host: String, port: Int, fingerprint: String) {
        job = scope.launch(Dispatchers.IO) {
            var error: String? = null
            try {
                val (tls, _) = PcConnection.openTls(host, port, fingerprint)
                socket = tls
                tls.soTimeout = 0
                tls.outputStream.write(ProtocolCodec.encode(VideoHello))
                val input = BufferedInputStream(tls.inputStream, 256 * 1024)
                while (true) {
                    when (val packet = VideoPackets.read(input) ?: break) {
                        is VideoFormat -> {
                            decoder.reset(packet)
                            onFormat(packet.width, packet.height)
                        }
                        is VideoFrame -> decoder.submit(packet)
                    }
                }
            } catch (e: IOException) {
                if (socket?.isClosed != true) error = "画面连接断开：${e.message ?: e.javaClass.simpleName}"
            } finally {
                runCatching { socket?.close() }
                decoder.release()
                onEnded(error)
            }
        }
    }

    fun close() {
        runCatching { socket?.close() }
        job?.cancel()
    }
}

/**
 * MediaCodec H.264 decoding in asynchronous mode on its own thread. Configured from the first keyframe after each
 * [reset] (its SPS and PPS); every decoded frame is shown at once, for the lowest latency.
 */
private class H264Decoder(private val surface: Surface) {
    private val thread = HandlerThread("Mouse SAR decoder").apply { start() }
    private val handler = Handler(thread.looper)
    private var codec: MediaCodec? = null
    private var format: VideoFormat? = null
    private val freeInputs = ArrayDeque<Int>()
    private val pending = ArrayDeque<VideoFrame>()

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

    fun release() = handler.post {
        stopCodec()
        thread.quitSafely()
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
            codec = MediaCodec.createDecoderByType(MediaFormat.MIMETYPE_VIDEO_AVC).apply {
                setCallback(callback, handler)
                configure(mediaFormat, surface, null, 0)
                start()
            }
            true
        } catch (e: Exception) {
            stopCodec()
            false
        }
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
            if (codec !== this@H264Decoder.codec) return
            // Start over from the next keyframe (the 电脑端 sends one every two seconds).
            stopCodec()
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
            } catch (e: IllegalStateException) {
                stopCodec()
                return
            }
        }
    }

    private fun stopCodec() {
        codec?.let { runCatching { it.stop() }; runCatching { it.release() } }
        codec = null
        freeInputs.clear()
        pending.clear()
    }

    private companion object {
        const val MAX_PENDING = 30
    }
}

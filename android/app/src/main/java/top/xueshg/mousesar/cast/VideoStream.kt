package top.xueshg.mousesar.cast

import android.os.SystemClock
import android.view.Surface
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import top.xueshg.mousesar.connection.PcConnection
import top.xueshg.mousesar.connection.problemOf
import top.xueshg.mousesar.core.cast.VideoFormat
import top.xueshg.mousesar.core.cast.VideoFrame
import top.xueshg.mousesar.core.cast.VideoPackets
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import top.xueshg.mousesar.core.protocol.VideoHello
import java.io.BufferedInputStream
import java.io.IOException
import javax.net.ssl.SSLSocket

/** Where a [VideoStream] is on its way to a picture. */
sealed interface VideoState {
    data object Connecting : VideoState

    /** Connected; [frames] pictures have arrived, but none is on screen yet. */
    data class Waiting(val frames: Int) : VideoState

    data object Playing : VideoState

    /** It ended; [reason] is null when the 电脑端 simply closed it. */
    data class Ended(val reason: String?) : VideoState
}

/**
 * The 投屏 video connection: a second TLS connection to the 电脑端, separate from the control one so video never
 * delays input. Decodes the H.264 stream straight onto a surface.
 *
 * Decoders and graphics drivers can swallow pictures without any error, so it watches whether one really reaches the
 * screen ([onPictureShown]). If not, it switches to the phone's software decoder, then asks the 电脑端 for the
 * compatible way (no graphics driver there), before giving up with a reason.
 */
class VideoStream(
    surface: Surface,
    private val compatible: Boolean,
    private val onFormat: (width: Int, height: Int) -> Unit,
    private val onState: (VideoState) -> Unit,
) {
    @Volatile private var socket: SSLSocket? = null
    @Volatile private var shown = false
    @Volatile private var frames = 0
    @Volatile private var closed = false
    private val decoder = H264Decoder(surface, needKeyframe = { wish(WANT_KEYFRAME) })

    fun start(scope: CoroutineScope, host: String, port: Int, fingerprint: String) {
        onState(VideoState.Connecting)
        scope.launch(Dispatchers.IO) {
            var error: String? = null
            val watchdog = launch { watch() }
            try {
                val (tls, _) = PcConnection.openTls(host, port, fingerprint)
                socket = tls
                if (closed) return@launch
                tls.soTimeout = 0
                tls.outputStream.write(ProtocolCodec.encode(VideoHello))
                if (compatible) wish(WANT_COMPATIBLE)
                onState(VideoState.Waiting(0))
                val input = BufferedInputStream(tls.inputStream, 256 * 1024)
                while (true) {
                    when (val packet = VideoPackets.read(input) ?: break) {
                        is VideoFormat -> {
                            decoder.reset(packet)
                            onFormat(packet.width, packet.height)
                        }
                        is VideoFrame -> {
                            frames++
                            decoder.submit(packet)
                        }
                    }
                }
                error = failure // closing our own end can look like the 电脑端 closing it
            } catch (e: IOException) {
                error = failure ?: problemOf(e)
            } finally {
                watchdog.cancel()
                runCatching { socket?.close() }
                decoder.release()
                if (!closed) onState(VideoState.Ended(error))
            }
        }
    }

    /** The surface has a new picture on it. */
    fun onPictureShown() {
        if (shown) return
        shown = true
        onState(VideoState.Playing)
    }

    @Volatile private var failure: String? = null

    private suspend fun CoroutineScope.watch() {
        var waited = 0L
        var step = 0
        while (isActive && !shown) {
            delay(TICK_MILLIS)
            if (socket == null) continue // still connecting: that has its own timeout
            waited += TICK_MILLIS
            if (!shown) onState(VideoState.Waiting(frames))
            // How long the decoder has had enough pictures without one of them reaching the screen.
            val stuck = decoder.workingSince.let { if (it == 0L) 0 else SystemClock.uptimeMillis() - it }
            when {
                step == 0 && stuck >= 1_500 -> { step = 1; decoder.useSoftware() }
                // Not this phone's decoder then: something about the pictures.
                step == 1 && stuck >= 3_000 -> { step = 2; decoder.expectNew(); wish(WANT_COMPATIBLE) }
                (step == 2 && stuck >= 6_000) || (frames > 0 && waited >= 45_000) ->
                    return giveUp("手机收到了画面，但解码不出来${decoder.lastError?.let { "（$it）" } ?: ""}")
                // The 电脑端 itself notices when its driver delivers nothing; this is for when it does not.
                frames == 0 && waited >= 15_000 -> return giveUp("已经连上电脑，但一直没有收到画面")
            }
        }
    }

    private fun giveUp(reason: String) {
        failure = reason
        runCatching { socket?.close() }
    }

    /** Sends one of the wishes the 电脑端 understands on this connection (older ones ignore them). */
    private fun wish(what: Int) {
        val out = runCatching { socket?.outputStream }.getOrNull() ?: return
        Thread { runCatching { out.write(byteArrayOf(what.toByte())) } }.start()
    }

    fun close() {
        closed = true
        val open = socket ?: return
        // Closing TLS writes to the network, which Android forbids on the main thread.
        Thread { runCatching { open.close() } }.start()
    }

    private companion object {
        const val TICK_MILLIS = 250L
        const val WANT_KEYFRAME = 1
        const val WANT_COMPATIBLE = 2
    }
}

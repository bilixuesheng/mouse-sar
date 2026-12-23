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
import java.util.concurrent.Executors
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
 * Decoders can swallow pictures without any error, so it watches whether one comes out and goes to the screen
 * ([onPictureShown]). If not, it tries the phone's decoder in simpler ways, then asks the 电脑端 for the compatible
 * way (no graphics driver there), before giving up with a reason.
 */
class VideoStream(
    surface: Surface,
    fps: Int,
    private val compatible: Boolean,
    private val onFormat: (width: Int, height: Int) -> Unit,
    private val onState: (VideoState) -> Unit,
) {
    @Volatile private var socket: SSLSocket? = null
    @Volatile private var shown = false
    @Volatile private var frames = 0
    @Volatile private var closed = false
    /** What the 电脑端 is told goes out here: never on the threads that decode or draw. */
    private val talk = Executors.newSingleThreadExecutor()
    internal val meter = CastMeter()
    private val decoder = H264Decoder(surface, fps, needKeyframe = { tell(WANT_KEYFRAME) }, taken = { tell(PICTURE_TAKEN) }, shown = ::onPictureShown)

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
                tell(WILL_REPORT)
                if (compatible) tell(WANT_COMPATIBLE)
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
                            meter.arrived(packet.ptsMicros, packet.data.size)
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
                talk.shutdown()
                if (!closed) onState(VideoState.Ended(error))
            }
        }
    }

    private fun onPictureShown(ptsMicros: Long) {
        meter.shown(ptsMicros)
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
                step < 2 && stuck >= 1_500 -> { step++; decoder.simplify() }
                // Not this phone's decoder then: something about the pictures.
                step == 2 && stuck >= 3_000 -> { step = 3; decoder.expectNew(); tell(WANT_COMPATIBLE) }
                (step == 3 && stuck >= 6_000) || (frames > 0 && waited >= 45_000) ->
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

    /** Tells the 电脑端 one of the things it understands on this connection (older ones ignore them). */
    private fun tell(what: Int) {
        runCatching { talk.execute { runCatching { socket?.outputStream?.write(what) } } } // refused once it is over
    }

    fun close() {
        closed = true
        val open = socket ?: return
        // Closing TLS writes to the network, which Android forbids on the main thread.
        Thread { runCatching { open.close() } }.start()
    }

    /** [close], for when the surface is about to be gone: it is no longer drawn on after this. */
    fun closeNow() {
        close()
        decoder.release()
        decoder.awaitRelease(SURFACE_MILLIS)
    }

    private companion object {
        const val TICK_MILLIS = 250L

        /** Decoders stop within a few milliseconds; one that hangs must not freeze the app. */
        const val SURFACE_MILLIS = 500L
        const val WANT_KEYFRAME = 1
        const val WANT_COMPATIBLE = 2

        /** One for each picture, so that no more are made than get here in time; [WILL_REPORT] says that they will come. */
        const val PICTURE_TAKEN = 3
        const val WILL_REPORT = 4
    }
}

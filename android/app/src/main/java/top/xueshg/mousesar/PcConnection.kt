package top.xueshg.mousesar

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import top.xueshg.mousesar.core.protocol.Handshake
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import top.xueshg.mousesar.core.protocol.ProtocolException
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Socket
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Plaintext TCP control connection to the 电脑端 (protocol v0). Single use: create a new one to reconnect.
 * [onMessage] receives messages from the 电脑端 on a background thread.
 */
class PcConnection(
    private val scope: CoroutineScope,
    private val onMessage: (Message) -> Unit = {},
    private val onClosed: () -> Unit,
) {
    private val socket = Socket()
    private val outgoing = Channel<Message>(Channel.UNLIMITED)
    private val closed = AtomicBoolean(false)

    /** Connects and sends the handshake; throws [IOException] on failure. */
    suspend fun connect(host: String) = withContext(Dispatchers.IO) {
        socket.tcpNoDelay = true
        socket.connect(InetSocketAddress(host, ProtocolCodec.DEFAULT_PORT), 3000)
        val output = socket.getOutputStream()
        output.write(ProtocolCodec.encode(Handshake(ProtocolCodec.CURRENT_VERSION)))
        scope.launch(Dispatchers.IO) {
            try {
                for (message in outgoing) output.write(ProtocolCodec.encode(message))
            } catch (_: IOException) {
            } finally {
                close()
            }
        }
        scope.launch(Dispatchers.IO) {
            try {
                val input = socket.getInputStream()
                while (true) onMessage(ProtocolCodec.readFrame(input) ?: break)
            } catch (_: IOException) {
            } catch (_: ProtocolException) {
            } finally {
                close()
            }
        }
    }

    fun send(messages: List<Message>) {
        messages.forEach { outgoing.trySend(it) }
    }

    fun close() {
        if (!closed.compareAndSet(false, true)) return
        outgoing.close()
        runCatching { socket.close() }
        onClosed()
    }
}

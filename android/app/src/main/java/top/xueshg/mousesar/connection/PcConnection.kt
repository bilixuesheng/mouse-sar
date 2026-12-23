package top.xueshg.mousesar.connection

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import top.xueshg.mousesar.core.cast.MoveLog
import top.xueshg.mousesar.core.pairing.PairingCrypto
import top.xueshg.mousesar.core.protocol.Handshake
import top.xueshg.mousesar.core.protocol.Heartbeat
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.PairMethod
import top.xueshg.mousesar.core.protocol.PairOutcome
import top.xueshg.mousesar.core.protocol.PairRequest
import top.xueshg.mousesar.core.protocol.PairResult
import top.xueshg.mousesar.core.protocol.Ping
import top.xueshg.mousesar.core.protocol.Pong
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import top.xueshg.mousesar.core.protocol.ProtocolException
import top.xueshg.mousesar.core.protocol.Welcome
import top.xueshg.mousesar.core.protocol.RelativeMove
import java.io.BufferedInputStream
import java.io.ByteArrayOutputStream
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.util.concurrent.atomic.AtomicBoolean
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLException
import javax.net.ssl.SSLSocket

/** The 电脑端 presented a different certificate than the one remembered when pairing. */
class PcIdentityMismatchException : IOException("电脑端证书与配对时不一致")

/**
 * One TLS control connection to a 电脑端 (protocol v0). [open] connects and handshakes; an unpaired 手机端 then
 * calls [pair]; [start] begins exchanging messages. Single use: open a new one to reconnect.
 */
class PcConnection private constructor(
    private val socket: SSLSocket,
    private val input: InputStream,
    /** SHA-256 of the 电脑端's certificate (lowercase hex). */
    val serverFingerprint: String,
    /** The 电脑端's reply to the handshake: whether this 手机端 is paired, and the 电脑端's name. */
    val welcome: Welcome,
) {
    private val outgoing = Channel<Message>(Channel.UNLIMITED)

    /** The cursor moves sent, to know where the 独立光标 is before the 电脑端 says so. */
    val moves = MoveLog()

    /** How long the 电脑端 took to answer the last [ping], in milliseconds; null before the first answer. */
    val roundTripMillis: StateFlow<Float?> get() = _roundTripMillis
    private val _roundTripMillis = MutableStateFlow<Float?>(null)
    @Volatile private var pinged = Ping(0) to 0L
    private val closed = AtomicBoolean(false)
    private var onClosed: () -> Unit = {}

    /** Sends a 配对请求 and waits for the answer; with a PIN the user may first have to click 允许 on the 电脑端. */
    suspend fun pair(method: PairMethod, secret: ByteArray, deviceName: String): PairOutcome = withContext(Dispatchers.IO) {
        val proof = PairingCrypto.proof(secret, PhoneIdentity.fingerprint, serverFingerprint)
        socket.soTimeout = PAIR_TIMEOUT_MILLIS
        val output = socket.outputStream
        output.write(ProtocolCodec.encode(PairRequest(method, proof, deviceName)))
        coroutineScope {
            // Keep the link alive while the user decides; the 电脑端 drops connections that go quiet.
            val heartbeat = launch {
                while (isActive) {
                    delay(HEARTBEAT_MILLIS)
                    runCatching { output.write(ProtocolCodec.encode(Heartbeat)) }
                }
            }
            try {
                readUntil<PairResult>(input).result
            } finally {
                heartbeat.cancel()
            }
        }
    }

    /** Starts the reader and writer; [onMessage] runs on a background thread, [onClosed] once when it ends. */
    fun start(scope: CoroutineScope, onMessage: (Message) -> Unit, onClosed: () -> Unit) {
        this.onClosed = onClosed
        // The 电脑端 answers every 心跳, so this long without data means the link is dead: drop it and reconnect.
        socket.soTimeout = READ_TIMEOUT_MILLIS
        val output = socket.outputStream
        scope.launch {
            while (!closed.get()) {
                outgoing.trySend(Heartbeat)
                delay(HEARTBEAT_MILLIS)
            }
        }
        scope.launch(Dispatchers.IO) {
            try {
                val batch = ByteArrayOutputStream(512)
                for (first in outgoing) {
                    writeBatch(first, batch)
                    output.write(batch.toByteArray())
                }
            } catch (_: IOException) {
            } finally {
                close()
            }
        }
        scope.launch(Dispatchers.IO) {
            try {
                while (true) {
                    val message = ProtocolCodec.readFrame(input) ?: break
                    if (message is Pong) answered(message) else onMessage(message)
                }
            } catch (_: IOException) {
            } catch (_: ProtocolException) {
            } finally {
                close()
            }
        }
    }

    /**
     * Everything already waiting goes out in one write (one TLS record, one system call), with consecutive cursor moves
     * merged, so a burst of touch events never queues up behind itself.
     */
    private fun writeBatch(first: Message, batch: ByteArrayOutputStream) {
        batch.reset()
        var dx = 0
        var dy = 0
        fun flushMove() {
            if (dx != 0 || dy != 0) {
                moves.sent(dx, dy)
                batch.write(ProtocolCodec.encode(RelativeMove(dx, dy)))
            }
            dx = 0; dy = 0
        }
        var message: Message? = first
        while (message != null) {
            if (message is RelativeMove && (dx + message.dx) in Short.MIN_VALUE..Short.MAX_VALUE &&
                (dy + message.dy) in Short.MIN_VALUE..Short.MAX_VALUE
            ) {
                dx += message.dx; dy += message.dy
            } else {
                flushMove()
                batch.write(ProtocolCodec.encode(message))
            }
            message = outgoing.tryReceive().getOrNull()
        }
        flushMove()
    }

    fun send(messages: List<Message>) {
        messages.forEach {
            if (it is RelativeMove) moves.asked(it.dx, it.dy)
            outgoing.trySend(it)
        }
    }

    /** Asks the 电脑端 for an answer, to see how long it takes ([roundTripMillis]). */
    fun ping() {
        val ping = Ping((pinged.first.id + 1) and 0xFF)
        pinged = ping to System.nanoTime()
        outgoing.trySend(ping)
    }

    private fun answered(pong: Pong) {
        val (ping, at) = pinged
        if (pong.id == ping.id) _roundTripMillis.value = (System.nanoTime() - at) / 1e6f
    }

    fun close() {
        if (!closed.compareAndSet(false, true)) return
        outgoing.close()
        runCatching { socket.close() }
        onClosed()
    }

    companion object {
        private const val CONNECT_TIMEOUT_MILLIS = 3_000
        private const val HANDSHAKE_TIMEOUT_MILLIS = 10_000
        private const val PAIR_TIMEOUT_MILLIS = 90_000
        private const val HEARTBEAT_MILLIS = 5_000L
        private const val READ_TIMEOUT_MILLIS = 15_000

        /** "Expedited forwarding" (DSCP 46), what calls use: on Wi-Fi such packets get the air before ordinary ones. */
        private const val EXPEDITED = 46 shl 2

        /**
         * Connects over TLS and handshakes. With [expectedFingerprint] the 电脑端 must present that certificate
         * ([PcIdentityMismatchException] otherwise); without it any certificate is accepted (PIN pairing).
         */
        suspend fun open(host: String, port: Int, expectedFingerprint: String?): PcConnection = withContext(Dispatchers.IO) {
            val (socket, fingerprint) = openTls(host, port, expectedFingerprint)
            try {
                socket.outputStream.write(ProtocolCodec.encode(Handshake(ProtocolCodec.CURRENT_VERSION)))
                val input = BufferedInputStream(socket.inputStream)
                val welcome = readUntil<Welcome>(input)
                PcConnection(socket, input, fingerprint, welcome)
            } catch (e: Exception) {
                runCatching { socket.close() }
                throw if (e is ProtocolException) IOException("电脑端回应异常：${e.message}") else e
            }
        }

        /**
         * A TLS socket to the 电脑端, presenting this phone's certificate. Blocking: call on an IO thread. Returns the
         * socket and the 电脑端 certificate's fingerprint; see [open] for [expectedFingerprint]. Wi-Fi sends it ahead of
         * other traffic unless it is [bulk].
         */
        fun openTls(host: String, port: Int, expectedFingerprint: String?, bulk: Boolean = false): Pair<SSLSocket, String> {
            val trust = PcTrustManager(expectedFingerprint)
            val tls = SSLContext.getInstance("TLS").apply { init(arrayOf(PhoneIdentity.keyManager()), arrayOf(trust), null) }
            val plain = Socket()
            try {
                plain.tcpNoDelay = true
                plain.connect(InetSocketAddress(host, port), CONNECT_TIMEOUT_MILLIS)
                plain.soTimeout = HANDSHAKE_TIMEOUT_MILLIS
                if (!bulk) runCatching { plain.trafficClass = EXPEDITED }
                val socket = tls.socketFactory.createSocket(plain, host, port, true) as SSLSocket
                socket.enabledProtocols = socket.supportedProtocols.filter { it == "TLSv1.2" || it == "TLSv1.3" }.toTypedArray()
                try {
                    socket.startHandshake()
                } catch (e: SSLException) {
                    val seen = trust.seenFingerprint
                    if (expectedFingerprint != null && seen != null && seen != expectedFingerprint) throw PcIdentityMismatchException()
                    throw e
                }
                return socket to (trust.seenFingerprint ?: throw SSLException("No server certificate"))
            } catch (e: Exception) {
                runCatching { plain.close() }
                throw e
            }
        }

        private inline fun <reified T : Message> readUntil(input: InputStream): T {
            while (true) {
                val message = ProtocolCodec.readFrame(input) ?: throw EOFException("电脑端断开了连接")
                if (message is T) return message
            }
        }
    }
}

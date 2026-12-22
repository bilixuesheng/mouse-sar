package top.xueshg.mousesar.connection

import android.content.Context
import android.os.Build
import android.provider.Settings
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import top.xueshg.mousesar.core.pairing.PairingCrypto
import top.xueshg.mousesar.core.pairing.PairingInvite
import top.xueshg.mousesar.core.pairing.hexToBytes
import top.xueshg.mousesar.core.protocol.ClipboardText
import top.xueshg.mousesar.core.protocol.DisconnectReason
import top.xueshg.mousesar.core.protocol.Disconnected
import top.xueshg.mousesar.core.protocol.FileOffer
import top.xueshg.mousesar.core.protocol.Heartbeat
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.PairMethod
import top.xueshg.mousesar.core.protocol.PairOutcome
import top.xueshg.mousesar.core.protocol.SetDeviceName
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.transfer.Transfers
import java.io.IOException
import java.util.concurrent.atomic.AtomicReference
import kotlin.math.min

/**
 * 连接层: the one control connection this 手机端 has, shared by the Activity and the 悬浮窗. Connects to 已配对
 * 电脑端, pairs new ones by QR code or PIN, reconnects on its own when the link drops, and reports the state for
 * the UI to follow.
 */
object ConnectionManager {
    sealed interface State {
        data object Idle : State
        data class Connecting(val pcName: String) : State
        data class Connected(val pc: PairedPc, val connection: PcConnection) : State

        /** The link dropped; trying again until it is back, the user gives up, or the 电脑端 refuses. */
        data class Reconnecting(val pc: PairedPc) : State
    }

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val _state = MutableStateFlow<State>(State.Idle)
    private val _incoming = MutableSharedFlow<Message>(extraBufferCapacity = 64)
    private val _notices = MutableSharedFlow<String>(extraBufferCapacity = 8)
    private var reconnectJob: Job? = null

    /** Whether the automatic connection at app start was already tried; it happens once per process. */
    @Volatile
    var autoConnectTried = false

    val state: StateFlow<State> = _state.asStateFlow()

    /** Messages from the 电脑端, on a background thread. */
    val incoming: SharedFlow<Message> = _incoming.asSharedFlow()

    /** Short texts worth a toast, e.g. that the connection dropped. */
    val notices: SharedFlow<String> = _notices.asSharedFlow()

    val isConnected: Boolean get() = _state.value is State.Connected

    /** Connects to a 已配对 电脑端 at [host]; returns an error text for the user, or null on success. */
    suspend fun connect(context: Context, pc: PairedPc, host: String = pc.host): String? = attempt(pc.name) {
        val connection = PcConnection.open(host, pc.port, pc.fingerprint)
        if (!connection.welcome.paired) {
            connection.close()
            PairedPcs.get(context).remove(pc.fingerprint)
            return@attempt "“${pc.name}”已经移除了这台手机，请重新配对"
        }
        attach(context, connection, host, pc.port)
        null
    }

    /** PIN 配对 with the 电脑端 at [host]; the user then has to click 允许 there. */
    suspend fun pairWithPin(context: Context, host: String, port: Int, pin: String): String? = attempt(host) {
        val connection = PcConnection.open(host, port, expectedFingerprint = null)
        pairAndAttach(context, connection, host, port, PairMethod.Pin, PairingCrypto.pinSecret(pin))
    }

    /** 扫码配对: tries each address in the QR code; the 电脑端 must present the certificate it names. */
    suspend fun pairWithQr(context: Context, invite: PairingInvite): String? = attempt(invite.pcName) {
        var lastError: IOException? = null
        for (host in invite.hosts) {
            val connection = try {
                PcConnection.open(host, invite.port, invite.fingerprint)
            } catch (e: IOException) {
                lastError = e
                continue
            }
            return@attempt pairAndAttach(context, connection, host, invite.port, PairMethod.QrCode, invite.token.hexToBytes())
        }
        throw lastError ?: IOException("二维码里没有可用的地址")
    }

    fun send(messages: List<Message>) {
        (_state.value as? State.Connected)?.connection?.send(messages)
    }

    /** The user disconnects (or gives up reconnecting): back to the 首页, no automatic reconnection. */
    fun disconnect() {
        reconnectJob?.cancel()
        val current = _state.value
        _state.value = State.Idle
        (current as? State.Connected)?.connection?.close()
    }

    /** Tries at once instead of at the end of the current pause: the phone was just taken in hand. */
    fun retryNow(context: Context) {
        (_state.value as? State.Reconnecting)?.let { reconnect(context.applicationContext, it.pc) }
    }

    /** Restores the connection to [pc] after the system had killed the app. */
    fun resume(context: Context, pc: PairedPc) {
        if (_state.compareAndSet(State.Idle, State.Reconnecting(pc))) {
            autoConnectTried = true
            reconnect(context.applicationContext, pc)
        }
    }

    private suspend fun pairAndAttach(
        context: Context,
        connection: PcConnection,
        host: String,
        port: Int,
        method: PairMethod,
        secret: ByteArray,
    ): String? {
        if (!connection.welcome.paired) {
            val outcome = try {
                connection.pair(method, secret, deviceName(context))
            } catch (e: IOException) {
                connection.close()
                throw e
            }
            val error = when (outcome) {
                PairOutcome.Accepted -> null
                PairOutcome.Rejected -> "电脑端拒绝了配对"
                PairOutcome.WrongCode -> if (method == PairMethod.Pin) "PIN 不正确" else "二维码已失效，请重新扫码"
            }
            if (error != null) {
                connection.close()
                return error
            }
        }
        attach(context, connection, host, port)
        return null
    }

    private fun attach(context: Context, connection: PcConnection, host: String, port: Int) {
        val pc = PairedPc(connection.serverFingerprint, connection.welcome.pcName, host, port, System.currentTimeMillis())
        PairedPcs.get(context).save(pc)
        val connected = State.Connected(pc, connection)
        _state.value = connected
        val kicked = AtomicReference<DisconnectReason?>(null)
        connection.start(
            scope,
            onMessage = { message ->
                when (message) {
                    is Disconnected -> kicked.set(message.reason)
                    Heartbeat -> Unit
                    is ClipboardText, is FileOffer -> Transfers.onMessage(context, pc, message)
                    else -> _incoming.tryEmit(message)
                }
            },
            onClosed = {
                val reason = kicked.get()
                when {
                    reason == null -> if (_state.compareAndSet(connected, State.Reconnecting(pc))) reconnect(context, pc)
                    _state.compareAndSet(connected, State.Idle) -> {
                        if (reason == DisconnectReason.Removed) PairedPcs.get(context).remove(pc.fingerprint)
                        _notices.tryEmit(
                            when (reason) {
                                DisconnectReason.ByUser -> "“${pc.name}”断开了这台手机"
                                DisconnectReason.All -> "“${pc.name}”断开了所有手机"
                                DisconnectReason.Removed -> "“${pc.name}”移除了这台手机，需要重新配对"
                            },
                        )
                    }
                }
            },
        )
        // The 电脑端 forgets a phone's 光标模式 and cursor look when it disconnects, and the name may have changed
        // since pairing: tell it again every time.
        connection.send(listOf(SetDeviceName(deviceName(context))) + AppSettings.get(context).cursorMessages())
        Transfers.onConnected(context)
    }

    /** 自动重连: retries with growing pauses, using the 电脑端's current address when it is heard on the LAN. */
    private fun reconnect(context: Context, pc: PairedPc) {
        reconnectJob?.cancel()
        reconnectJob = scope.launch {
            val discovery = Discovery.pcs(context)
            val keepListening = launch { discovery.collect {} }
            var pause = 1_000L
            try {
                while (isActive && _state.value == State.Reconnecting(pc)) {
                    val host = discovery.value.firstOrNull { it.fingerprint == pc.fingerprint }?.host ?: pc.host
                    val connection = try {
                        PcConnection.open(host, pc.port, pc.fingerprint)
                    } catch (e: PcIdentityMismatchException) {
                        giveUp(pc, "“${pc.name}”的身份和配对时不一样，已停止重连")
                        return@launch
                    } catch (e: IOException) {
                        delay(pause)
                        pause = min(pause * 2, 10_000)
                        continue
                    }
                    if (_state.value != State.Reconnecting(pc)) {
                        connection.close() // the user gave up meanwhile
                    } else if (!connection.welcome.paired) {
                        connection.close()
                        PairedPcs.get(context).remove(pc.fingerprint)
                        giveUp(pc, "“${pc.name}”已经移除了这台手机，请重新配对")
                    } else {
                        attach(context, connection, host, pc.port)
                        _notices.tryEmit("已重新连接“${pc.name}”")
                    }
                    return@launch
                }
            } finally {
                keepListening.cancel()
            }
        }
    }

    private fun giveUp(pc: PairedPc, notice: String) {
        if (_state.compareAndSet(State.Reconnecting(pc), State.Idle)) _notices.tryEmit(notice)
    }

    /**
     * One connect or pair attempt. It goes on when the page that asked for it is left, so [state] never gets stuck
     * halfway; how it failed is then told as a notice.
     */
    private suspend fun attempt(label: String, block: suspend () -> String?): String? {
        val work = scope.async { run(label, block) }
        return try {
            work.await()
        } catch (e: CancellationException) {
            scope.launch { work.await()?.let(_notices::tryEmit) }
            throw e
        }
    }

    /** Does the work of [attempt], keeping [state] right and turning failures into text for the user. */
    private suspend fun run(label: String, block: suspend () -> String?): String? {
        autoConnectTried = true
        disconnect()
        _state.value = State.Connecting(label)
        return try {
            block().also { if (it != null) _state.value = State.Idle }
        } catch (e: IOException) {
            _state.value = State.Idle
            problemOf(e)
        }
    }

    /** How the 电脑端 will show this 手机端: the 设备名称 chosen in 设置, else [systemDeviceName]. */
    fun deviceName(context: Context): String =
        AppSettings.get(context).deviceName.trim().ifEmpty { systemDeviceName(context) }

    /** The name set in system settings, else the model. */
    fun systemDeviceName(context: Context): String =
        Settings.Global.getString(context.contentResolver, Settings.Global.DEVICE_NAME)?.takeIf { it.isNotBlank() }
            ?: "${Build.MANUFACTURER} ${Build.MODEL}"
}

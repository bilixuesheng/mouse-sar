package top.xueshg.mousesar.connection

import android.content.Context
import android.os.Build
import android.provider.Settings
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import top.xueshg.mousesar.core.pairing.PairingCrypto
import top.xueshg.mousesar.core.pairing.PairingInvite
import top.xueshg.mousesar.core.pairing.hexToBytes
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.PairMethod
import top.xueshg.mousesar.core.protocol.PairOutcome
import java.io.IOException

/**
 * 连接层: the one control connection this 手机端 has, shared by the Activity and the 悬浮窗. Connects to 已配对
 * 电脑端, pairs new ones by QR code or PIN, and reports the state for the UI to follow.
 */
object ConnectionManager {
    sealed interface State {
        data object Idle : State
        data class Connecting(val pcName: String) : State
        data class Connected(val pc: PairedPc, val connection: PcConnection) : State
    }

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val _state = MutableStateFlow<State>(State.Idle)
    private val _incoming = MutableSharedFlow<Message>(extraBufferCapacity = 64)
    private val _notices = MutableSharedFlow<String>(extraBufferCapacity = 8)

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

    fun disconnect() {
        (_state.value as? State.Connected)?.connection?.close()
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
        connection.start(
            scope,
            onMessage = { _incoming.tryEmit(it) },
            onClosed = {
                if (_state.compareAndSet(connected, State.Idle)) _notices.tryEmit("与“${pc.name}”的连接已断开")
            },
        )
    }

    /** Runs one connect or pair attempt, keeping [state] right and turning failures into text for the user. */
    private suspend fun attempt(label: String, block: suspend () -> String?): String? {
        disconnect()
        _state.value = State.Connecting(label)
        return try {
            block().also { if (it != null) _state.value = State.Idle }
        } catch (e: PcIdentityMismatchException) {
            _state.value = State.Idle
            "电脑端的身份和配对时不一样，可能有人冒充。如果电脑端重装过，请删除它后重新配对。"
        } catch (e: IOException) {
            _state.value = State.Idle
            "连接失败：${e.message ?: e.javaClass.simpleName}"
        }
    }

    /** How the 电脑端 will show this 手机端: the name set in system settings, else the model. */
    fun deviceName(context: Context): String =
        Settings.Global.getString(context.contentResolver, Settings.Global.DEVICE_NAME)?.takeIf { it.isNotBlank() }
            ?: "${Build.MANUFACTURER} ${Build.MODEL}"
}

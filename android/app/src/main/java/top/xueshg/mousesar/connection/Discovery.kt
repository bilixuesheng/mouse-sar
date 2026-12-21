package top.xueshg.mousesar.connection

import android.content.Context
import android.net.wifi.WifiManager
import android.os.SystemClock
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.retryWhen
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.isActive
import top.xueshg.mousesar.core.discovery.DiscoveredPc
import top.xueshg.mousesar.core.discovery.DiscoveredPcs
import top.xueshg.mousesar.core.protocol.Announce
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetSocketAddress
import java.net.SocketTimeoutException

/**
 * 局域网发现: listens for the 电脑端's UDP [Announce] broadcasts. Shared by everyone who needs it; the socket is
 * open only while someone collects [pcs] (and for a few seconds after).
 */
object Discovery {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    @Volatile
    private var flow: StateFlow<List<DiscoveredPc>>? = null

    fun pcs(context: Context): StateFlow<List<DiscoveredPc>> = flow ?: synchronized(this) {
        flow ?: listen(context.applicationContext)
            .stateIn(scope, SharingStarted.WhileSubscribed(5_000), emptyList())
            .also { flow = it }
    }

    private fun listen(context: Context) = flow {
        val wifi = context.getSystemService(WifiManager::class.java)
        // Some phones drop broadcast packets to save power unless an app holds this lock.
        val lock = wifi?.createMulticastLock("mousesar-discovery")?.apply { setReferenceCounted(false); acquire() }
        val socket = DatagramSocket(null).apply {
            reuseAddress = true
            broadcast = true
            soTimeout = 1_000
            bind(InetSocketAddress(ProtocolCodec.DISCOVERY_PORT))
        }
        val pcs = DiscoveredPcs()
        val buffer = ByteArray(1500)
        try {
            emit(emptyList())
            while (currentCoroutineContext().isActive) {
                val packet = DatagramPacket(buffer, buffer.size)
                val changed = try {
                    socket.receive(packet)
                    val announce = runCatching { ProtocolCodec.decode(packet.data.copyOf(packet.length)) }.getOrNull()
                    val host = packet.address?.hostAddress
                    announce is Announce && host != null && pcs.heard(announce, host, SystemClock.elapsedRealtime())
                } catch (_: SocketTimeoutException) {
                    pcs.expire(SystemClock.elapsedRealtime())
                }
                if (changed) emit(pcs.current())
            }
        } finally {
            socket.close()
            lock?.release()
        }
    }.flowOn(Dispatchers.IO).retryWhen { cause, _ ->
        // E.g. the port is briefly taken while an old socket closes: try again shortly.
        (cause is IOException).also { if (it) delay(2_000) }
    }
}

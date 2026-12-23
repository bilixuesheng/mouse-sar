package top.xueshg.mousesar.transfer

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.SystemClock
import android.util.Log
import androidx.core.app.NotificationCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.getAndUpdate
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import top.xueshg.mousesar.R
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.connection.PairedPc
import top.xueshg.mousesar.connection.PcConnection
import top.xueshg.mousesar.connection.problemOf
import top.xueshg.mousesar.core.protocol.ClipboardText
import top.xueshg.mousesar.core.protocol.FetchFile
import top.xueshg.mousesar.core.protocol.FetchPath
import top.xueshg.mousesar.core.protocol.FileAccepted
import top.xueshg.mousesar.core.protocol.FileDone
import top.xueshg.mousesar.core.protocol.FileOffer
import top.xueshg.mousesar.core.protocol.FileRefused
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import top.xueshg.mousesar.core.protocol.ProtocolException
import top.xueshg.mousesar.core.protocol.RequestClipboard
import top.xueshg.mousesar.core.protocol.SendFile
import top.xueshg.mousesar.core.protocol.SetClipboardSync
import top.xueshg.mousesar.core.transfer.FileChunks
import top.xueshg.mousesar.settings.AppSettings
import java.io.BufferedInputStream
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import javax.net.ssl.SSLSocket

enum class TransferState { Waiting, Running, Done, Failed }

/** One file on its way to or from the 电脑端, as the user sees it. [size] is -1 when not known, [uri] opens it here. */
data class Transfer(
    val id: Int,
    val pc: PairedPc,
    val name: String,
    val size: Long,
    val incoming: Boolean,
    val state: TransferState,
    val moved: Long = 0,
    val uri: Uri? = null,
    val problem: String? = null,
    /** 浏览磁盘: the folder of the 电脑端 it goes to; of a file that comes in, where it is there. Else empty. */
    val place: String = "",
)

/**
 * 剪贴板互传 and 文件互传 with the connected 电脑端. Every file travels on a connection of its own, two at a time, so
 * mouse moves never wait behind it. Lives as long as the process, whatever page is open.
 */
object Transfers {
    private const val MAX_FINISHED = 30
    private const val PROGRESS_MILLIS = 100L
    private const val SILENCE_MILLIS = 30_000
    private const val CHANNEL = "received"
    private const val MAX_CLIPBOARD_BYTES = 60_000

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val lanes = Semaphore(2)
    private val sockets = HashMap<Int, SSLSocket>()
    private var nextId = 0
    private val _list = MutableStateFlow<List<Transfer>>(emptyList())
    private val _notices = MutableSharedFlow<String>(extraBufferCapacity = 8)

    /** Newest first. */
    val list = _list.asStateFlow()

    /** Short texts worth a toast. */
    val notices = _notices.asSharedFlow()

    /** The text both sides have already, so that it is not sent back where it came from. */
    @Volatile private var sharedText: String? = null

    /** When the clip was copied that [syncClipboard] saw last. */
    @Volatile private var seenAt = 0L

    /** The user asked for the 电脑端's clipboard and is waiting. */
    @Volatile private var asked = false

    // --- clipboard ---

    /** What the 电脑端 sent on the control connection. */
    fun onMessage(context: Context, pc: PairedPc, message: Message) {
        when (message) {
            is ClipboardText -> {
                val wanted = asked
                asked = false
                if (message.text.isEmpty()) {
                    if (wanted) _notices.tryEmit("电脑的剪贴板是空的")
                    return
                }
                sharedText = message.text
                scope.launch(Dispatchers.Main) {
                    runCatching { clipboard(context).setPrimaryClip(ClipData.newPlainText("Mouse SAR", message.text)) }
                        .onSuccess { if (wanted) _notices.tryEmit("已复制到手机剪贴板") }
                        .onFailure { Log.w("MouseSar", "Clipboard refused", it) }
                }
            }
            is FileOffer -> {
                asked = false
                fetch(context.applicationContext, pc, message)
            }
            else -> Unit
        }
    }

    fun fetchClipboard() {
        asked = true
        ConnectionManager.send(listOf(RequestClipboard))
    }

    /** Sends what is on this phone's clipboard: text to the 电脑端's clipboard, pictures and files as files. */
    fun sendClipboard(context: Context) {
        val clip = runCatching { clipboard(context).primaryClip }.getOrNull()
        val uris = clip?.let { c -> (0 until c.itemCount).mapNotNull { c.getItemAt(it).uri } }.orEmpty()
        if (uris.isNotEmpty()) return sendFiles(context, uris)
        val text = clip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(context)?.toString().orEmpty()
        if (text.isEmpty()) _notices.tryEmit("手机的剪贴板是空的") else if (sendText(text)) _notices.tryEmit("已放到电脑剪贴板")
    }

    /** Returns false (and says why) when it cannot be sent. */
    fun sendText(text: String): Boolean {
        if (text.toByteArray(Charsets.UTF_8).size > MAX_CLIPBOARD_BYTES) {
            _notices.tryEmit("这段文字太长，请存成文件再发")
            return false
        }
        sharedText = text
        ConnectionManager.send(listOf(ClipboardText(text)))
        return true
    }

    /**
     * 剪贴板同步: called when the app comes to the front or something is copied in it. Android lets no app read the
     * clipboard in the background, so what was copied elsewhere goes over when the user is back here.
     */
    fun syncClipboard(context: Context) {
        if (!AppSettings.get(context).clipboardSync || !ConnectionManager.isConnected) return
        // Looking at the contents makes the system tell the user so: only when they are new.
        val copiedAt = runCatching { clipboard(context).primaryClipDescription?.timestamp }.getOrNull() ?: return
        if (copiedAt == seenAt) return
        seenAt = copiedAt
        val clip = runCatching { clipboard(context).primaryClip }.getOrNull() ?: return
        if (clip.description.extras?.getBoolean(SENSITIVE) == true || clip.itemCount == 0) return
        val text = clip.getItemAt(0).text?.toString().orEmpty()
        if (text.isEmpty() || text == sharedText || text.toByteArray(Charsets.UTF_8).size > MAX_CLIPBOARD_BYTES) return
        sendText(text)
    }

    /** ClipDescription.EXTRA_IS_SENSITIVE, which password managers set on every Android version. */
    private const val SENSITIVE = "android.content.extra.IS_SENSITIVE"

    private fun clipboard(context: Context) = context.getSystemService(ClipboardManager::class.java)

    // --- files ---

    /** What another app shared while there was no 电脑端 to send it to. */
    private val pending = MutableStateFlow<Pair<List<Uri>, String?>?>(null)

    /** Something shared from another app: files go as files, text to the 电脑端's clipboard; at once, or once connected. */
    fun share(context: Context, uris: List<Uri>, text: String?) {
        if (!ConnectionManager.isConnected) {
            pending.value = uris to text
            _notices.tryEmit("连上电脑后就会发过去")
            return
        }
        if (uris.isNotEmpty()) sendFiles(context, uris) else if (!text.isNullOrEmpty() && sendText(text)) _notices.tryEmit("已放到电脑剪贴板")
    }

    /** A connection is there (again): the 电脑端 forgets what a phone wants when it goes. */
    fun onConnected(context: Context) {
        if (AppSettings.get(context).clipboardSync) ConnectionManager.send(listOf(SetClipboardSync(true)))
        pending.getAndUpdate { null }?.let { (uris, text) -> share(context, uris, text) }
    }

    private fun connectedPc(): PairedPc? =
        (ConnectionManager.state.value as? ConnectionManager.State.Connected)?.pc.also { if (it == null) _notices.tryEmit("还没有连上电脑") }

    /** 浏览磁盘: fetches files of the 电脑端 by their paths. */
    fun download(context: Context, files: List<PcFile>) {
        val pc = connectedPc() ?: return
        val app = context.applicationContext
        scope.launch {
            val done = files.map { it to add(pc, it.name, it.size, incoming = true, uri = null, place = it.path) }
                .map { (file, id) -> async { receive(app, pc, id, file.name, FetchPath(file.path)) } }
                .awaitAll().filterNotNull()
            // One notification for each would bury the others.
            if (done.size == 1) announce(app, done[0])
            else if (done.isNotEmpty()) _notices.tryEmit("${done.size} 个文件已存到“${PhoneFiles.PLACE}”")
        }
    }

    /** @param folder 浏览磁盘: the folder of the 电脑端 they go to instead of where received files go. */
    fun sendFiles(context: Context, uris: List<Uri>, folder: String = "") {
        val pc = connectedPc() ?: return
        val app = context.applicationContext
        scope.launch {
            // Listed all at once, so the user sees what is still to come.
            uris.map { uri ->
                val file = PhoneFiles.describe(app, uri)
                file to add(pc, file.name, file.size, incoming = false, uri, folder)
            }.forEach { (file, id) -> launch { send(app, pc, file, id, folder) } }
        }
    }

    fun cancel(id: Int) {
        fail(id, "已取消")
        synchronized(sockets) { sockets[id] }?.let { socket -> scope.launch { runCatching { socket.close() } } }
    }

    fun clearFinished() = _list.update { list -> list.filter { it.state == TransferState.Waiting || it.state == TransferState.Running } }

    /** Whether a failed one can be moved again: what the 电脑端 offered, it has to offer again. */
    fun canRetry(transfer: Transfer) = !transfer.incoming || transfer.place.isNotEmpty()

    fun retry(context: Context, transfer: Transfer) {
        _list.update { list -> list.filter { it.id != transfer.id } }
        if (transfer.incoming) download(context, listOf(PcFile(transfer.place, transfer.name, transfer.size)))
        else transfer.uri?.let { sendFiles(context, listOf(it), transfer.place) }
    }

    fun open(context: Context, transfer: Transfer) {
        val intent = viewIntent(transfer.uri ?: return, transfer.name)
        try {
            context.startActivity(intent)
        } catch (_: ActivityNotFoundException) {
            _notices.tryEmit("手机上没有能打开它的应用。文件在“${PhoneFiles.PLACE}”")
        }
    }

    private suspend fun send(context: Context, pc: PairedPc, file: PickedFile, id: Int, folder: String) = move(id, pc) { socket, input ->
        val contents = try {
            context.contentResolver.openInputStream(file.uri)
        } catch (e: SecurityException) {
            throw IOException("没有读取它的权限了，请重新选择", e)
        } ?: throw IOException("打不开这个文件")
        contents.use {
            val output = socket.outputStream
            output.write(ProtocolCodec.encode(SendFile(file.size, file.name, folder)))
            input.expect<FileAccepted>()
            try {
                val sent = FileChunks.send(it, output, progress(id))
                change(id) { t -> t.copy(moved = sent) }
            } catch (e: IOException) {
                input.refusal()?.let { reason -> throw IOException(reason) }
                throw e
            }
            input.expect<FileDone>()
        }
        file.uri
    }

    private fun fetch(context: Context, pc: PairedPc, offer: FileOffer) {
        val id = add(pc, offer.name, offer.size, incoming = true, uri = null)
        scope.launch { receive(context, pc, id, offer.name, FetchFile(offer.id))?.let { announce(context, it) } }
    }

    /** Fetches the file that [request] asks for; null when it did not arrive. */
    private suspend fun receive(context: Context, pc: PairedPc, id: Int, name: String, request: Message): Transfer? {
        move(id, pc) { socket, input ->
            socket.outputStream.write(ProtocolCodec.encode(request))
            input.expect<FileAccepted>()
            val uri = PhoneFiles.receive(context, name) { FileChunks.receive(input, it, progress(id)) }
            socket.outputStream.write(ProtocolCodec.encode(FileDone))
            uri
        }
        return _list.value.firstOrNull { it.id == id && it.state == TransferState.Done }
    }

    /** One file on a connection of its own; [work] returns where the file is on this phone. */
    private suspend fun move(id: Int, pc: PairedPc, work: (SSLSocket, InputStream) -> Uri) = lanes.withPermit {
        if (_list.value.none { it.id == id && it.state == TransferState.Waiting }) return@withPermit // cancelled meanwhile
        change(id) { it.copy(state = TransferState.Running) }
        try {
            val (socket, _) = PcConnection.openTls(pc.host, pc.port, pc.fingerprint, bulk = true)
            synchronized(sockets) { sockets[id] = socket }
            socket.use {
                if (_list.value.none { t -> t.id == id && t.state == TransferState.Running }) return@withPermit
                it.soTimeout = SILENCE_MILLIS
                val uri = work(it, BufferedInputStream(it.inputStream, 64 * 1024))
                change(id) { t -> t.copy(state = TransferState.Done, uri = uri, size = if (t.size >= 0) t.size else t.moved) }
            }
        } catch (e: IOException) {
            fail(id, problemOf(e))
        } catch (e: ProtocolException) {
            fail(id, "和电脑端的版本对不上，请把两边都更新到最新")
        } catch (e: RuntimeException) {
            // From whatever app or storage the file belongs to.
            Log.w("MouseSar", "Transfer failed", e)
            fail(id, "手机读写这个文件时出错")
        } finally {
            synchronized(sockets) { sockets.remove(id) }
        }
    }

    private inline fun <reified T : Message> InputStream.expect() {
        when (val message = ProtocolCodec.readFrame(this)) {
            is T -> Unit
            is FileRefused -> throw IOException(message.reason)
            null -> throw EOFException("电脑端中断了传输")
            else -> throw ProtocolException("Unexpected $message")
        }
    }

    /** Why the 电脑端 stopped taking the file, if it still managed to say so. */
    private fun InputStream.refusal(): String? = runCatching { (ProtocolCodec.readFrame(this) as? FileRefused)?.reason }.getOrNull()

    private fun add(pc: PairedPc, name: String, size: Long, incoming: Boolean, uri: Uri?, place: String = ""): Int {
        val id = synchronized(this) { ++nextId }
        _list.update { listOf(Transfer(id, pc, name, size, incoming, TransferState.Waiting, uri = uri, place = place)) + it }
        return id
    }

    private fun progress(id: Int): (Long) -> Unit {
        var shownAt = 0L
        return { moved ->
            val now = SystemClock.uptimeMillis()
            if (now - shownAt >= PROGRESS_MILLIS) {
                shownAt = now
                change(id) { it.copy(moved = moved) }
            }
        }
    }

    private fun change(id: Int, how: (Transfer) -> Transfer) = _list.update { list ->
        val changed = list.map { if (it.id == id && it.state != TransferState.Failed && it.state != TransferState.Done) how(it) else it }
        // The oldest finished ones go.
        val over = changed.filter { it.state == TransferState.Done || it.state == TransferState.Failed }.drop(MAX_FINISHED).toSet()
        if (over.isEmpty()) changed else changed.filter { it !in over }
    }

    private fun fail(id: Int, problem: String) = change(id) { it.copy(state = TransferState.Failed, problem = problem) }

    private fun viewIntent(uri: Uri, name: String) = Intent(Intent.ACTION_VIEW)
        .setDataAndType(uri, PhoneFiles.mimeOf(name))
        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)

    /** Tells the user, wherever they are, that a file from the 电脑端 has arrived; tapping opens it. */
    private fun announce(context: Context, transfer: Transfer) {
        _notices.tryEmit("收到“${transfer.name}”")
        val manager = context.getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(NotificationChannel(CHANNEL, "收到的文件", NotificationManager.IMPORTANCE_DEFAULT))
        val open = PendingIntent.getActivity(
            context, transfer.id, Intent.createChooser(viewIntent(transfer.uri ?: return, transfer.name), "打开“${transfer.name}”"),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        runCatching {
            manager.notify(
                "received", transfer.id,
                NotificationCompat.Builder(context, CHANNEL)
                    .setSmallIcon(R.drawable.ic_cursor)
                    .setContentTitle("收到“${transfer.name}”")
                    .setContentText("来自“${transfer.pc.name}”，在${PhoneFiles.PLACE}")
                    .setContentIntent(open)
                    .setAutoCancel(true)
                    .build(),
            )
        }
    }
}

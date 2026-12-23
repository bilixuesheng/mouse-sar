package top.xueshg.mousesar.transfer

import android.icu.text.Collator
import android.icu.text.RuleBasedCollator
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import top.xueshg.mousesar.connection.PairedPc
import top.xueshg.mousesar.connection.PcConnection
import top.xueshg.mousesar.core.protocol.FileRefused
import top.xueshg.mousesar.core.protocol.FolderEntries
import top.xueshg.mousesar.core.protocol.ListFolder
import top.xueshg.mousesar.core.protocol.PcEntry
import top.xueshg.mousesar.core.protocol.PcEntryKind
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import top.xueshg.mousesar.core.protocol.ProtocolException
import java.io.BufferedInputStream
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.net.SocketTimeoutException
import java.util.Locale

/** A folder of the 电脑端 on the way from its drives to the open one. */
data class Crumb(val name: String, val path: String)

/** A file of the 电脑端 to fetch. */
data class PcFile(val path: String, val name: String, val size: Long)

enum class PcOrder(val label: String) { Name("按名称"), Time("最近修改的在前"), Size("大的在前") }

private const val SILENCE_MILLIS = 30_000 // a disk may have to spin up first

/** 浏览磁盘: what is in a folder of the 电脑端, by name; an empty path is its drives and usual folders. The exceptions' texts are for the user. */
suspend fun listPcFolder(pc: PairedPc, path: String): List<PcEntry> = withContext(Dispatchers.IO) {
    val (socket, _) = PcConnection.openTls(pc.host, pc.port, pc.fingerprint, bulk = true)
    socket.use {
        it.soTimeout = SILENCE_MILLIS
        it.outputStream.write(ProtocolCodec.encode(ListFolder(path)))
        readFolder(BufferedInputStream(it.inputStream, 64 * 1024))
    }.sortedWith(compareBy(nameOrder()) { it.name })
}

internal fun readFolder(input: InputStream): List<PcEntry> {
    val entries = mutableListOf<PcEntry>()
    while (true) {
        val message = try {
            ProtocolCodec.readFrame(input) ?: throw EOFException()
        } catch (e: IOException) {
            // A 电脑端 from before this could be asked hangs up, one way or another.
            if (entries.isNotEmpty() || e is SocketTimeoutException) throw e
            throw IOException("电脑端没有回应。请把电脑上的 Mouse SAR 更新到最新版本再试。", e)
        }
        when (message) {
            is FileRefused -> throw IOException(message.reason)
            is FolderEntries -> {
                entries += message.entries
                if (message.last) return entries
            }
            else -> throw ProtocolException("Unexpected $message")
        }
    }
}

/** As Windows' Explorer does: "2" before "10", Chinese by its sound. */
internal fun nameOrder(): Comparator<String> {
    val collator = Collator.getInstance(Locale.CHINA)
    (collator as? RuleBasedCollator)?.numericCollation = true
    return Comparator { a, b -> collator.compare(a, b) }
}

/** Folders first; those already sorted by name stay so among equals. */
fun List<PcEntry>.inOrder(order: PcOrder): List<PcEntry> {
    val sorted = when (order) {
        PcOrder.Name -> this
        PcOrder.Time -> sortedByDescending { it.time }
        PcOrder.Size -> sortedByDescending { it.size }
    }
    return sorted.sortedBy { it.kind == PcEntryKind.File }
}

/** Where [entry] of the folder [path] is. */
fun pathOf(path: String, entry: PcEntry): String {
    if (entry.path.isNotEmpty()) return entry.path
    val separator = if ('\\' in path) "\\" else "/"
    return path.removeSuffix(separator) + separator + entry.name
}

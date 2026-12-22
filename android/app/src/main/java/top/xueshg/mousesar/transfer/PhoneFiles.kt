package top.xueshg.mousesar.transfer

import android.Manifest
import android.content.ContentResolver
import android.content.ContentValues
import android.content.Context
import android.content.pm.PackageManager
import android.media.MediaScannerConnection
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.provider.OpenableColumns
import android.webkit.MimeTypeMap
import androidx.annotation.RequiresApi
import androidx.core.content.FileProvider
import java.io.File
import java.io.IOException
import java.io.OutputStream

/** A file another app handed over to be sent. */
data class PickedFile(val uri: Uri, val name: String, val size: Long)

/** Files on this phone: what the user picked to send, and where files from the 电脑端 go (下载/Mouse SAR). */
object PhoneFiles {
    private const val FOLDER = "Mouse SAR"

    /** Where received files are, for the user. */
    const val PLACE = "下载/$FOLDER"

    fun describe(context: Context, uri: Uri): PickedFile {
        var name: String? = null
        var size = -1L
        try {
            context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { row ->
                if (row.moveToFirst()) {
                    row.getColumnIndex(OpenableColumns.DISPLAY_NAME).takeIf { it >= 0 }?.let { name = row.getString(it) }
                    row.getColumnIndex(OpenableColumns.SIZE).takeIf { it >= 0 && !row.isNull(it) }?.let { size = row.getLong(it) }
                }
            }
        } catch (_: RuntimeException) {
            // Any app can be behind this, and some answer such questions badly. The file itself may still open.
        }
        return PickedFile(uri, name?.takeIf { it.isNotBlank() } ?: fallbackName(context.contentResolver, uri), size)
    }

    private fun fallbackName(resolver: ContentResolver, uri: Uri): String {
        val last = uri.lastPathSegment?.substringAfterLast('/')?.takeIf { it.isNotBlank() } ?: "文件"
        val extension = MimeTypeMap.getSingleton().getExtensionFromMimeType(runCatching { resolver.getType(uri) }.getOrNull())
        return if (extension == null || last.endsWith(".$extension", ignoreCase = true)) last else "$last.$extension"
    }

    fun mimeOf(name: String): String =
        MimeTypeMap.getSingleton().getMimeTypeFromExtension(name.substringAfterLast('.', "").lowercase()) ?: "application/octet-stream"

    /** On Android 9 the shared 下载 folder needs the user's permission; without it files stay in the app's own folder. */
    fun needsPermission(context: Context) = Build.VERSION.SDK_INT < 29 &&
        context.checkSelfPermission(Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED

    /** Stores a file from the 电脑端: [write] gets the stream, and nothing is left behind if it throws. Returns how to open it. */
    fun receive(context: Context, name: String, write: (OutputStream) -> Unit): Uri =
        if (Build.VERSION.SDK_INT >= 29) receiveInMediaStore(context.contentResolver, safeName(name), write)
        else receiveInFolder(context, safeName(name), write)

    @RequiresApi(29)
    private fun receiveInMediaStore(resolver: ContentResolver, name: String, write: (OutputStream) -> Unit): Uri {
        val values = ContentValues().apply {
            put(MediaStore.MediaColumns.DISPLAY_NAME, name)
            put(MediaStore.MediaColumns.MIME_TYPE, mimeOf(name))
            put(MediaStore.MediaColumns.RELATIVE_PATH, "${Environment.DIRECTORY_DOWNLOADS}/$FOLDER")
            put(MediaStore.MediaColumns.IS_PENDING, 1)
        }
        val uri = try {
            resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values)
        } catch (e: IllegalStateException) {
            throw IOException("手机存不下这个文件", e) // the system gives up after so many files of one name
        } ?: throw IOException("手机的下载文件夹现在不能用")
        try {
            (resolver.openOutputStream(uri) ?: throw IOException("手机的下载文件夹现在不能用")).use(write)
            resolver.update(uri, ContentValues().apply { put(MediaStore.MediaColumns.IS_PENDING, 0) }, null, null)
            return uri
        } catch (e: Exception) {
            runCatching { resolver.delete(uri, null, null) }
            throw e
        }
    }

    private fun receiveInFolder(context: Context, name: String, write: (OutputStream) -> Unit): Uri {
        val shared = !needsPermission(context)
        @Suppress("DEPRECATION")
        val folder = if (shared) File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), FOLDER)
        else context.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS) ?: context.filesDir.resolve("received")
        if (!folder.isDirectory && !folder.mkdirs()) throw IOException("手机的下载文件夹现在不能用")
        var file = File(folder, name)
        var number = 1
        while (!file.createNewFile()) {
            file = File(folder, "${name.substringBeforeLast('.')} (${number++})" + name.substringAfterLast('.', "").let { if (it.isEmpty()) "" else ".$it" })
        }
        try {
            file.outputStream().use(write)
        } catch (e: Exception) {
            file.delete()
            throw e
        }
        if (shared) MediaScannerConnection.scanFile(context, arrayOf(file.path), null, null)
        return FileProvider.getUriForFile(context, "${context.packageName}.updates", file)
    }

    /** A name from the 电脑端 is only a suggestion, never a path. */
    internal fun safeName(name: String): String = name.substringAfterLast('/').substringAfterLast('\\')
        .filter { !it.isISOControl() && it.category != CharCategory.FORMAT }.trim().trimStart('.').take(150).ifEmpty { "文件" }
}

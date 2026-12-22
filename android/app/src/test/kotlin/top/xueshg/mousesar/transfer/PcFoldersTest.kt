package top.xueshg.mousesar.transfer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import top.xueshg.mousesar.core.protocol.FileRefused
import top.xueshg.mousesar.core.protocol.FolderEntries
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.PcEntry
import top.xueshg.mousesar.core.protocol.PcEntryKind.Drive
import top.xueshg.mousesar.core.protocol.PcEntryKind.File
import top.xueshg.mousesar.core.protocol.PcEntryKind.Folder
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import java.io.ByteArrayInputStream
import java.io.IOException
import java.io.InputStream
import java.net.SocketTimeoutException

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class PcFoldersTest {
    private fun answer(vararg messages: Message) = ByteArrayInputStream(messages.map { ProtocolCodec.encode(it) }.fold(ByteArray(0)) { all, it -> all + it })

    private fun problem(input: InputStream) = assertThrows(IOException::class.java) { readFolder(input) }

    @Test
    fun `a long folder comes in several parts`() {
        val (a, b, c) = listOf("a", "b", "c").map { PcEntry(File, it, 1, 2) }
        assertEquals(listOf(a, b, c), readFolder(answer(FolderEntries(false, listOf(a, b)), FolderEntries(true, listOf(c)))))
        assertEquals(emptyList<PcEntry>(), readFolder(answer(FolderEntries(true, emptyList()))))
    }

    @Test
    fun `why a folder cannot be shown`() {
        assertEquals("没有权限打开这个文件夹。", problem(answer(FileRefused("没有权限打开这个文件夹。"))).message)
        // One from before 浏览磁盘 hangs up.
        assertTrue("更新" in problem(answer()).message!!)
        // Gone halfway, or slow, is something else.
        assertTrue("更新" !in problem(answer(FolderEntries(false, listOf(PcEntry(File, "a"))))).message.orEmpty())
        assertThrows(SocketTimeoutException::class.java) { readFolder(object : InputStream() { override fun read() = throw SocketTimeoutException() }) }
    }

    @Test
    fun `names go as in the Explorer`() {
        assertEquals(listOf("图 2", "图 10", "文档", "照片"), listOf("照片", "图 10", "文档", "图 2").sortedWith(nameOrder()))
        assertEquals(listOf("a1", "A2", "b"), listOf("b", "A2", "a1").sortedWith(nameOrder()))
    }

    @Test
    fun `folders stay in front in every order`() {
        val old = PcEntry(File, "a", size = 9, time = 1)
        val new = PcEntry(File, "b", size = 5, time = 3)
        val folder = PcEntry(Folder, "c", time = 2)
        val entries = listOf(old, new, folder)
        assertEquals(listOf(folder, old, new), entries.inOrder(PcOrder.Name))
        assertEquals(listOf(folder, new, old), entries.inOrder(PcOrder.Time))
        assertEquals(listOf(folder, old, new), entries.inOrder(PcOrder.Size))
    }

    @Test
    fun `where something is`() {
        assertEquals("D:\\", pathOf("", PcEntry(Drive, "数据 (D:)", path = "D:\\")))
        assertEquals("D:\\照片", pathOf("D:\\", PcEntry(Folder, "照片")))
        assertEquals("D:\\照片\\a.jpg", pathOf("D:\\照片", PcEntry(File, "a.jpg")))
        assertEquals("/tmp/desktop/a", pathOf("/tmp/desktop", PcEntry(File, "a")))
    }
}

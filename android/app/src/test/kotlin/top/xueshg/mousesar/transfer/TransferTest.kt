package top.xueshg.mousesar.transfer

import org.junit.Assert.assertEquals
import org.junit.Test
import top.xueshg.mousesar.connection.PairedPc

class TransferTest {
    private val pc = PairedPc("f", "电脑", "10.0.0.2", 47831)

    private fun text(size: Long, incoming: Boolean, state: TransferState, moved: Long = 0, problem: String? = null) =
        describe(Transfer(1, pc, "a.txt", size, incoming, state, moved, problem = problem)) { "$it B" }

    @Test
    fun `each state in words`() {
        assertEquals("等待中 · 9 B", text(9, true, TransferState.Waiting))
        assertEquals("3 B / 9 B", text(9, false, TransferState.Running, 3))
        assertEquals("3 B", text(-1, false, TransferState.Running, 3))
        assertEquals("已收到 · 9 B", text(9, true, TransferState.Done))
        assertEquals("已发到电脑 · 9 B", text(9, false, TransferState.Done))
        assertEquals("电脑磁盘空间不够", text(9, false, TransferState.Failed, problem = "电脑磁盘空间不够"))
    }

    @Test
    fun `a name from the computer cannot leave the folder`() {
        assertEquals("evil.txt", PhoneFiles.safeName("../../evil.txt"))
        assertEquals("evil.txt", PhoneFiles.safeName("C:\\Windows\\evil.txt"))
    }
}

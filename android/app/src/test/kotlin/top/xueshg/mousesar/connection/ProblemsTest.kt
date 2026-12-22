package top.xueshg.mousesar.connection

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.EOFException
import java.io.IOException
import java.net.ConnectException
import java.net.SocketException
import java.net.SocketTimeoutException

class ProblemsTest {
    @Test
    fun `system errors become words that say what to do`() {
        val noNetwork = ConnectException("failed to connect to /10.0.0.2 (port 47831): connect failed: ENETUNREACH (Network is unreachable)")
        assertTrue(problemOf(noNetwork).startsWith("手机没有连上网络"))
        val refused = ConnectException("failed to connect to /10.0.0.2 (port 47831): connect failed: ECONNREFUSED (Connection refused)")
        assertTrue(problemOf(refused).contains("Mouse SAR 没有打开"))
        assertTrue(problemOf(SocketTimeoutException("failed to connect after 5000ms")).startsWith("连不上电脑"))
        assertEquals("和电脑的连接断开了。", problemOf(SocketException("Connection reset")))
        assertEquals("和电脑的连接断开了。", problemOf(EOFException()))
    }

    @Test
    fun `our own words stay as they are`() {
        assertEquals("电脑端拒绝了配对", problemOf(IOException("电脑端拒绝了配对")))
    }

    @Test
    fun `another computer under the same name is called out`() {
        assertTrue(problemOf(PcIdentityMismatchException()).contains("可能有人冒充"))
    }
}

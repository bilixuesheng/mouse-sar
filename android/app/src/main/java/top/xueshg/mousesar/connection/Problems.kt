package top.xueshg.mousesar.connection

import java.io.EOFException
import java.io.IOException
import java.net.ConnectException
import java.net.NoRouteToHostException
import java.net.SocketException
import java.net.SocketTimeoutException
import java.net.UnknownHostException
import javax.net.ssl.SSLException

/** What went wrong with a connection to the 电脑端, in words that say what to do about it. */
fun problemOf(e: IOException): String {
    val message = e.message.orEmpty()
    return when {
        e is PcIdentityMismatchException -> "电脑端的身份和配对时不一样，可能有人冒充。如果电脑端重装过，请移除它后重新配对。"
        message.any { it in '\u4E00'..'\u9FFF' } -> message // our own words, or the 电脑端's
        "ENETUNREACH" in message -> "手机没有连上网络。请先连上和电脑同一个 Wi-Fi。"
        e is UnknownHostException -> "电脑地址不对，请检查后再试。"
        "ECONNREFUSED" in message -> "找到了这台电脑，但上面的 Mouse SAR 没有打开。"
        e is SocketTimeoutException || e is ConnectException || e is NoRouteToHostException ->
            "连不上电脑。请确认电脑上的 Mouse SAR 开着、手机和电脑在同一个 Wi-Fi，并且 Windows 防火墙允许了 Mouse SAR。"
        e is EOFException || e is SocketException -> "和电脑的连接断开了。"
        e is SSLException -> "没能和电脑建立加密连接，请重新打开电脑上的 Mouse SAR 再试。"
        else -> "和电脑的连接出了问题（$message）。"
    }
}

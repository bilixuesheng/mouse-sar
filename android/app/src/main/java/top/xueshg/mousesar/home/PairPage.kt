package top.xueshg.mousesar.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.launch
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.core.protocol.ProtocolCodec
import top.xueshg.mousesar.ui.Hint
import top.xueshg.mousesar.ui.SectionCard
import top.xueshg.mousesar.ui.SubPageFrame
import top.xueshg.mousesar.ui.sharedContainer

/** Whom to pair with: a discovered 电脑端 ([name]), or an address the user types. */
data class PairTarget(val name: String? = null, val host: String = "", val port: Int = ProtocolCodec.DEFAULT_PORT) {
    /** Ties the page to the button or row that opened it (the container transform). */
    val key get() = "pair:$host"
}

/** PIN 配对: the address (unless it was discovered) and the PIN. Stays open while the 电脑端 asks, and to show why it failed. */
@Composable
fun PairPage(target: PairTarget, onBack: () -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val focus = LocalFocusManager.current
    var host by rememberSaveable { mutableStateOf(target.host) }
    var port by rememberSaveable { mutableStateOf(target.port.toString()) }
    var pin by rememberSaveable { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    val portNumber = port.toIntOrNull()?.takeIf { it in 1..65535 }

    SubPageFrame(target.name?.let { "与“$it”配对" } ?: "输入地址配对", onBack, Modifier.sharedContainer(target.key, page = true)) {
        SectionCard {
            Hint("在电脑上打开 Mouse SAR，把主窗口上显示的内容填到这里。")
            if (target.name == null) {
                OutlinedTextField(
                    host, { host = it.trim() }, label = { Text("电脑端 IP") }, singleLine = true, enabled = !busy,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, imeAction = ImeAction.Next),
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    port, { port = it.filter(Char::isDigit).take(5) }, label = { Text("端口") }, singleLine = true, enabled = !busy,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number, imeAction = ImeAction.Next),
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            OutlinedTextField(
                pin, { pin = it.filter(Char::isDigit).take(6) }, label = { Text("电脑端显示的 6 位 PIN") }, singleLine = true, enabled = !busy,
                textStyle = MaterialTheme.typography.headlineSmall,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword, imeAction = ImeAction.Done),
                modifier = Modifier.fillMaxWidth(),
            )
            error?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            Button(
                enabled = !busy && pin.length == 6 && host.isNotBlank() && portNumber != null,
                onClick = {
                    focus.clearFocus()
                    busy = true
                    error = null
                    scope.launch {
                        error = ConnectionManager.pairWithPin(context, host, portNumber!!, pin)
                        busy = false
                    }
                },
                modifier = Modifier.fillMaxWidth().height(52.dp),
                shapes = ButtonDefaults.shapes(),
            ) {
                if (busy) {
                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp), verticalAlignment = Alignment.CenterVertically) {
                        CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.5.dp)
                        Text("请在电脑上点“允许”…")
                    }
                } else {
                    Text("配对")
                }
            }
        }
    }
}

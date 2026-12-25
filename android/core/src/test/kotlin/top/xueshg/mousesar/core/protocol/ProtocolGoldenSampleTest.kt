package top.xueshg.mousesar.core.protocol

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.DynamicTest
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.TestFactory
import java.io.ByteArrayInputStream
import java.io.File

/** Every line of protocol/golden-samples.txt must encode to its bytes and decode back. */
class ProtocolGoldenSampleTest {
    private val samples: List<Pair<String, String>> =
        File(System.getProperty("mousesar.goldenSamples")).readLines()
            .filter { it.isNotBlank() && !it.startsWith("#") }
            .map { line -> line.split("|").let { it[0].trim() to it[1].trim() } }

    @TestFactory
    fun `encodes message to golden bytes`() = samples.map { (message, hex) ->
        DynamicTest.dynamicTest(message) { assertEquals(hex, ProtocolCodec.encode(parseMessage(message)).toHex()) }
    }

    @TestFactory
    fun `decodes golden bytes to message`() = samples.map { (message, hex) ->
        DynamicTest.dynamicTest(message) { assertEquals(parseMessage(message), ProtocolCodec.decode(hex.fromHex())) }
    }

    @Test
    fun `reads consecutive frames from a stream`() {
        val input = ByteArrayInputStream("00 05 02 00 03 FF FE 00 02 03 00".fromHex())

        assertEquals(RelativeMove(3, -2), ProtocolCodec.readFrame(input))
        assertEquals(ButtonDown(MouseButton.Left), ProtocolCodec.readFrame(input))
        assertNull(ProtocolCodec.readFrame(input))
    }

    @Test
    fun `a message from a newer PC is recognised as unknown, a broken one is refused`() {
        assertEquals(UnknownMessage(0xF0), ProtocolCodec.decode("00 03 F0 01 02".fromHex()))
        assertThrows(ProtocolException::class.java) { ProtocolCodec.decode("00 03 07 01 02".fromHex()) }
        assertThrows(ProtocolException::class.java) { ProtocolCodec.decode("00 02 73 00".fromHex()) }
    }

    @Test
    fun `rejects text that is not valid UTF-8`() {
        assertThrows(ProtocolException::class.java) { ProtocolCodec.decode("00 02 10 FF".fromHex()) }
    }

    private fun ByteArray.toHex() = joinToString(" ") { "%02X".format(it) }

    private fun String.fromHex() = split(" ").filter { it.isNotEmpty() }.map { it.toInt(16).toByte() }.toByteArray()

    private fun parseMessage(text: String): Message {
        val tokens = text.split(" ").filter { it.isNotEmpty() }
        val fields = tokens.drop(1).associate { it.substringBefore("=") to it.substringAfter("=") }
        return when (tokens[0]) {
            "Handshake" -> Handshake(fields.getValue("version").toInt())
            "RelativeMove" -> RelativeMove(fields.getValue("dx").toInt(), fields.getValue("dy").toInt())
            "MovedAt" -> MovedAt(fields.getValue("millis").toLong())
            "ButtonDown" -> ButtonDown(MouseButton.valueOf(fields.getValue("button")))
            "ButtonUp" -> ButtonUp(MouseButton.valueOf(fields.getValue("button")))
            "TextInput" -> TextInput(fields.getValue("text"))
            "KeyDown" -> KeyDown(fields.getValue("key").toInt())
            "KeyUp" -> KeyUp(fields.getValue("key").toInt())
            "PopupMessage" -> PopupMessage(
                title = fields.getValue("title"),
                content = fields.getValue("content"),
                fontSize = fields.getValue("fontSize").toInt(),
                autoCloseSeconds = fields.getValue("autoClose").takeUnless { it == "none" }?.toInt(),
                fullScreen = fields.getValue("fullScreen").toBooleanStrict(),
            )
            "PopupRejected" -> PopupRejected
            "Scroll" -> Scroll(fields.getValue("dx").toInt(), fields.getValue("dy").toInt())
            "Zoom" -> Zoom(fields.getValue("delta").toInt())
            "PairRequest" -> PairRequest(
                PairMethod.valueOf(fields.getValue("method")), fields.getValue("proof"), fields.getValue("deviceName"),
            )
            "PairResult" -> PairResult(PairOutcome.valueOf(fields.getValue("result")))
            "SetDeviceName" -> SetDeviceName(fields.getValue("name"))
            "Heartbeat" -> Heartbeat
            "DisplayList" -> DisplayList(
                fields.getValue("displays").takeIf { it.isNotEmpty() }?.split(";")?.map { d ->
                    val p = d.split(":")
                    val (w, h) = p[1].split("x")
                    DisplayInfo(p[0].toInt(), p[3], w.toInt(), h.toInt(), p[2] == "primary")
                } ?: emptyList(),
            )
            "RequestDisplays" -> RequestDisplays
            "StartCast" -> StartCast(
                fields.getValue("displayId").toInt(), fields.getValue("maxHeight").toInt(),
                fields.getValue("bitrateKbps").toInt(), fields.getValue("fps").toInt(),
            )
            "StopCast" -> StopCast
            "CastStarted" -> CastStarted(fields.getValue("displayId").toInt(), fields.getValue("width").toInt(), fields.getValue("height").toInt())
            "VideoHello" -> VideoHello
            "CastStopped" -> CastStopped(fields.getValue("reason"))
            "SetCursorMode" -> SetCursorMode(CursorMode.valueOf(fields.getValue("mode")))
            "CursorAppearance" -> CursorAppearance(
                fields.getValue("edge").toInt(16), fields.getValue("glow").toInt(16),
                fields.getValue("glowStrength").toInt(), fields.getValue("showLabel").toBooleanStrict(),
                (fields["size"] ?: "100").toInt(),
            )
            "TouchFrame" -> TouchFrame(
                fields.getValue("displayId").toInt(),
                fields.getValue("contacts").takeIf { it.isNotEmpty() }?.split(";")?.map { c ->
                    val p = c.split(":")
                    TouchContact(p[0].toInt(), TouchPhase.valueOf(p[1]), p[2].toInt(), p[3].toInt())
                } ?: emptyList(),
            )
            "Disconnected" -> Disconnected(DisconnectReason.valueOf(fields.getValue("reason")))
            "Welcome" -> Welcome(fields.getValue("paired").toBooleanStrict(), fields.getValue("pcName"))
            "Announce" -> Announce(fields.getValue("port").toInt(), fields.getValue("fingerprint"), fields.getValue("pcName"))
            "FollowCursor" -> FollowCursor(fields.getValue("on").toBooleanStrict())
            "CursorPosition" -> CursorPosition(fields.getValue("x").toInt(), fields.getValue("y").toInt())
            "CursorLabel" -> CursorLabel(fields.getValue("size").toInt(), fields.getValue("fill").toInt(16))
            "DrawOwnCursor" -> DrawOwnCursor(fields.getValue("on").toBooleanStrict())
            "DrawSystemCursor" -> DrawSystemCursor(fields.getValue("on").toBooleanStrict())
            "SystemCursorAt" -> fields.mapValues { it.value.toIntOrNull() ?: 0 }.let { f ->
                SystemCursorAt(f.getValue("x"), f.getValue("y"), f.getValue("width"), f.getValue("height"), f.getValue("moves"), f.getValue("shape"))
            }
            "SystemCursorShape" -> fields.mapValues { it.value.toIntOrNull() ?: 0 }.let { f ->
                SystemCursorShape(
                    f.getValue("id"), f.getValue("width"), f.getValue("height"), f.getValue("hotX"), f.getValue("hotY"), f.getValue("percent"),
                    fields.getValue("packed").chunked(2).map { it.toInt(16).toByte() }.toByteArray(),
                )
            }
            "OwnCursor" -> fields.mapValues { it.value.toIntOrNull() ?: 0 }.let { f ->
                OwnCursor(f.getValue("x"), f.getValue("y"), f.getValue("width"), f.getValue("height"), f.getValue("moves"), f.getValue("style"))
            }
            "Ping" -> Ping(fields.getValue("id").toInt())
            "Pong" -> Pong(fields.getValue("id").toInt())
            "ClipboardText" -> ClipboardText(fields.getValue("text"))
            "RequestClipboard" -> RequestClipboard
            "SetClipboardSync" -> SetClipboardSync(fields.getValue("on").toBooleanStrict())
            "FileOffer" -> FileOffer(fields.getValue("id").toInt(), fields.getValue("size").toLong(), fields.getValue("name"))
            "SendFile" -> SendFile(fields.getValue("size").toLong(), fields.getValue("name"), fields["folder"].orEmpty())
            "FetchFile" -> FetchFile(fields.getValue("id").toInt())
            "FileAccepted" -> FileAccepted
            "FileRefused" -> FileRefused(fields.getValue("reason"))
            "FileDone" -> FileDone
            "RequestWindows" -> RequestWindows
            "WindowList" -> WindowList(
                fields.getValue("windows").takeIf { it.isNotEmpty() }?.split(";")?.map { w ->
                    val p = w.split(":")
                    val (width, height) = p[1].split("x")
                    WindowInfo(p[0].toLong(), p[3], p[4], width.toInt(), height.toInt(), p[2] == "minimized")
                } ?: emptyList(),
            )
            "StartWindowCast" -> StartWindowCast(
                fields.getValue("windowId").toLong(), fields.getValue("maxHeight").toInt(),
                fields.getValue("bitrateKbps").toInt(), fields.getValue("fps").toInt(),
            )
            "WindowCastStarted" -> WindowCastStarted(
                fields.getValue("windowId").toLong(), fields.getValue("width").toInt(), fields.getValue("height").toInt(), fields.getValue("title"),
            )
            "WindowState" -> WindowState(WindowCondition.valueOf(fields.getValue("state")))
            "SetWindowInFront" -> SetWindowInFront(fields.getValue("on").toBooleanStrict())
            "ListFolder" -> ListFolder(fields.getValue("path"))
            "FolderEntries" -> FolderEntries(
                fields.getValue("last").toBooleanStrict(),
                fields.getValue("entries").takeIf { it.isNotEmpty() }?.split(";")?.map { e ->
                    val p = e.split(",")
                    PcEntry(PcEntryKind.valueOf(p[0]), p[3], p[1].toLong(), p[2].toLong(), p[4])
                } ?: emptyList(),
            )
            "FetchPath" -> FetchPath(fields.getValue("path"))
            else -> error("Unknown message in golden sample: $text")
        }
    }

    @Test
    fun `the pixels of a cursor are unpacked, and rubbish is not`() {
        val packed = "78DAFBFFFFFFFF060608F82F37E13F00464B0729".chunked(2).map { it.toInt(16).toByte() }.toByteArray()
        fun shape(width: Int, packed: ByteArray) = SystemCursorShape(1, width, 2, 1, 0, 100, packed)

        val pixels = shape(2, packed).pixels()!!

        assertEquals(listOf(0xFFFFFFFF, 0x80000000, 0x00000000, 0xFF1E90FF), pixels.map { it.toLong() and 0xFFFFFFFF })
        assertNull(shape(3, packed).pixels())
        assertNull(shape(2, byteArrayOf(1, 2, 3)).pixels())
        assertNull(shape(2, packed.copyOf(12)).pixels())
    }
}

package top.xueshg.mousesar.core.protocol

import top.xueshg.mousesar.core.pairing.hexToBytes
import top.xueshg.mousesar.core.pairing.toHex
import java.io.DataInputStream
import java.io.EOFException
import java.io.InputStream
import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.CodingErrorAction

/**
 * Encodes and decodes protocol frames: u16 length (big-endian, excluding itself) | u8 type | payload.
 * The byte-level source of truth is protocol/golden-samples.txt.
 */
object ProtocolCodec {
    const val CURRENT_VERSION = 0
    const val DEFAULT_PORT = 47800

    /** UDP port the 电脑端 sends [Announce] datagrams to. */
    const val DISCOVERY_PORT = 47801

    private const val TYPE_HANDSHAKE: Byte = 0x01
    private const val TYPE_RELATIVE_MOVE: Byte = 0x02
    private const val TYPE_BUTTON_DOWN: Byte = 0x03
    private const val TYPE_BUTTON_UP: Byte = 0x04
    private const val TYPE_TEXT_INPUT: Byte = 0x10
    private const val TYPE_KEY_DOWN: Byte = 0x11
    private const val TYPE_KEY_UP: Byte = 0x12
    private const val TYPE_POPUP_MESSAGE: Byte = 0x50
    private const val TYPE_POPUP_REJECTED: Byte = 0x51
    private const val POPUP_FLAG_FULL_SCREEN = 0x01
    private const val MAX_BODY_SIZE = 0xFFFF
    private const val TYPE_SCROLL: Byte = 0x05
    private const val TYPE_ZOOM: Byte = 0x06
    private const val TYPE_PAIR_REQUEST: Byte = 0x20
    private const val TYPE_PAIR_RESULT: Byte = 0x21
    private const val TYPE_WELCOME: Byte = 0x22
    private const val TYPE_SET_DEVICE_NAME: Byte = 0x24
    private const val TYPE_DISCONNECTED: Byte = 0x23
    private const val TYPE_HEARTBEAT: Byte = 0x07
    private const val TYPE_MOVED_AT: Byte = 0x08
    private const val TYPE_ANNOUNCE: Byte = 0x30
    private const val TYPE_DISPLAY_LIST: Byte = 0x40
    private const val TYPE_REQUEST_DISPLAYS: Byte = 0x41
    private const val TYPE_START_CAST: Byte = 0x42
    private const val TYPE_STOP_CAST: Byte = 0x43
    private const val TYPE_CAST_STARTED: Byte = 0x44
    private const val TYPE_VIDEO_HELLO: Byte = 0x45
    private const val TYPE_CAST_STOPPED: Byte = 0x46
    private const val TYPE_TOUCH_FRAME: Byte = 0x60
    private const val TYPE_SET_CURSOR_MODE: Byte = 0x70
    private const val TYPE_CURSOR_APPEARANCE: Byte = 0x71
    private const val TYPE_FOLLOW_CURSOR: Byte = 0x72
    private const val TYPE_CURSOR_POSITION: Byte = 0x73
    private const val TYPE_DRAW_OWN_CURSOR: Byte = 0x74
    private const val TYPE_OWN_CURSOR: Byte = 0x75
    private const val TYPE_PING: Byte = 0x76
    private const val TYPE_PONG: Byte = 0x77
    private const val TYPE_CURSOR_LABEL: Byte = 0x78
    private const val TYPE_DRAW_SYSTEM_CURSOR: Byte = 0x79
    private const val TYPE_SYSTEM_CURSOR_AT: Byte = 0x7A
    private const val TYPE_SYSTEM_CURSOR_SHAPE: Byte = 0x7B
    private const val TYPE_CLIPBOARD_TEXT: Byte = 0x80.toByte()
    private const val TYPE_REQUEST_CLIPBOARD: Byte = 0x81.toByte()
    private const val TYPE_SET_CLIPBOARD_SYNC: Byte = 0x82.toByte()
    private const val TYPE_FILE_OFFER: Byte = 0x83.toByte()
    private const val TYPE_SEND_FILE: Byte = 0x84.toByte()
    private const val TYPE_FETCH_FILE: Byte = 0x85.toByte()
    private const val TYPE_FILE_ACCEPTED: Byte = 0x86.toByte()
    private const val TYPE_FILE_REFUSED: Byte = 0x87.toByte()
    private const val TYPE_FILE_DONE: Byte = 0x88.toByte()
    private const val TYPE_REQUEST_WINDOWS: Byte = 0x90.toByte()
    private const val TYPE_WINDOW_LIST: Byte = 0x91.toByte()
    private const val TYPE_START_WINDOW_CAST: Byte = 0x92.toByte()
    private const val TYPE_WINDOW_CAST_STARTED: Byte = 0x93.toByte()
    private const val TYPE_WINDOW_STATE: Byte = 0x94.toByte()
    private const val TYPE_SET_WINDOW_IN_FRONT: Byte = 0x95.toByte()
    private const val TYPE_LIST_FOLDER: Byte = 0xA0.toByte()
    private const val TYPE_FOLDER_ENTRIES: Byte = 0xA1.toByte()
    private const val TYPE_FETCH_PATH: Byte = 0xA2.toByte()
    private const val MAX_TOUCH_CONTACTS = 10
    private const val WELCOME_FLAG_PAIRED = 0x01
    private const val HASH_LENGTH = 32
    private val KNOWN_TYPES = setOf(
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x10, 0x11, 0x12, 0x20, 0x21, 0x22, 0x23,
        0x24, 0x30, 0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x50, 0x51, 0x60, 0x70, 0x71,
        0x72, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x7B, 0x80, 0x81, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88,
        0x90, 0x91, 0x92, 0x93, 0x94, 0x95, 0xA0, 0xA1, 0xA2,
    )
    private val MAGIC = "MSAR".toByteArray(Charsets.US_ASCII)

    fun encode(message: Message): ByteArray {
        val body = when (message) {
            is Handshake -> byteArrayOf(TYPE_HANDSHAKE) + MAGIC + byteArrayOf(message.version.toUByteChecked())
            is RelativeMove -> ByteBuffer.allocate(5).put(TYPE_RELATIVE_MOVE)
                .putShort(message.dx.toShortChecked()).putShort(message.dy.toShortChecked()).array()
            is MovedAt -> ByteBuffer.allocate(5).put(TYPE_MOVED_AT).putInt(message.millis.toInt()).array()
            is ButtonDown -> byteArrayOf(TYPE_BUTTON_DOWN, message.button.code.toByte())
            is ButtonUp -> byteArrayOf(TYPE_BUTTON_UP, message.button.code.toByte())
            is TextInput -> byteArrayOf(TYPE_TEXT_INPUT) + message.text.toByteArray(Charsets.UTF_8)
            is SetDeviceName -> byteArrayOf(TYPE_SET_DEVICE_NAME) + message.name.toByteArray(Charsets.UTF_8)
            is KeyDown -> byteArrayOf(TYPE_KEY_DOWN, message.key.toUByteChecked())
            is KeyUp -> byteArrayOf(TYPE_KEY_UP, message.key.toUByteChecked())
            is PopupMessage -> encodePopup(message)
            PopupRejected -> byteArrayOf(TYPE_POPUP_REJECTED)
            is Scroll -> ByteBuffer.allocate(5).put(TYPE_SCROLL)
                .putShort(message.dx.toShortChecked()).putShort(message.dy.toShortChecked()).array()
            is Zoom -> ByteBuffer.allocate(3).put(TYPE_ZOOM).putShort(message.delta.toShortChecked()).array()
            is PairRequest -> byteArrayOf(TYPE_PAIR_REQUEST, message.method.code.toByte()) +
                hash(message.proof) + utf8WithLength(message.deviceName)
            is PairResult -> byteArrayOf(TYPE_PAIR_RESULT, message.result.code.toByte())
            Heartbeat -> byteArrayOf(TYPE_HEARTBEAT)
            is Disconnected -> byteArrayOf(TYPE_DISCONNECTED, message.reason.code.toByte())
            is Welcome -> byteArrayOf(TYPE_WELCOME, if (message.paired) WELCOME_FLAG_PAIRED.toByte() else 0) +
                utf8WithLength(message.pcName)
            is DisplayList -> byteArrayOf(TYPE_DISPLAY_LIST, message.displays.size.toUByteChecked()) +
                message.displays.fold(ByteArray(0)) { acc, d ->
                    acc + ByteBuffer.allocate(6).put(d.id.toUByteChecked()).putShort(d.width.toU16Checked())
                        .putShort(d.height.toU16Checked()).put(if (d.primary) 1 else 0).array() + utf8WithLength(d.name)
                }
            RequestDisplays -> byteArrayOf(TYPE_REQUEST_DISPLAYS)
            is StartCast -> ByteBuffer.allocate(7).put(TYPE_START_CAST).put(message.displayId.toUByteChecked())
                .putShort(message.maxHeight.toU16Checked()).putShort(message.bitrateKbps.toU16Checked())
                .put(message.fps.toUByteChecked()).array()
            StopCast -> byteArrayOf(TYPE_STOP_CAST)
            is CastStarted -> ByteBuffer.allocate(6).put(TYPE_CAST_STARTED).put(message.displayId.toUByteChecked())
                .putShort(message.width.toU16Checked()).putShort(message.height.toU16Checked()).array()
            VideoHello -> byteArrayOf(TYPE_VIDEO_HELLO)
            is CastStopped -> byteArrayOf(TYPE_CAST_STOPPED) + message.reason.toByteArray(Charsets.UTF_8)
            is SetCursorMode -> byteArrayOf(TYPE_SET_CURSOR_MODE, message.mode.code.toByte())
            is CursorAppearance -> byteArrayOf(TYPE_CURSOR_APPEARANCE) + rgb(message.edgeRgb) + rgb(message.glowRgb) +
                byteArrayOf(message.glowStrength.coerceIn(0, 100).toByte(), if (message.showLabel) 1 else 0) +
                if (message.sizePercent == 100) byteArrayOf()
                else byteArrayOf(message.sizePercent.coerceIn(CursorAppearance.MIN_SIZE_PERCENT, CursorAppearance.MAX_SIZE_PERCENT).toByte())
            is FollowCursor -> byteArrayOf(TYPE_FOLLOW_CURSOR, if (message.on) 1 else 0)
            is DrawOwnCursor -> byteArrayOf(TYPE_DRAW_OWN_CURSOR, if (message.on) 1 else 0)
            is OwnCursor -> ByteBuffer.allocate(12).put(TYPE_OWN_CURSOR)
                .putShort(message.x.toShort()).putShort(message.y.toShort()).putShort(message.width.toShort()).putShort(message.height.toShort())
                .putShort(message.moves.toShort()).put(message.style.toByte()).array()
            is DrawSystemCursor -> byteArrayOf(TYPE_DRAW_SYSTEM_CURSOR, if (message.on) 1 else 0)
            is SystemCursorAt -> message.run { shorts(TYPE_SYSTEM_CURSOR_AT, x, y, width, height, moves, shape) }
            is SystemCursorShape -> message.run { shorts(TYPE_SYSTEM_CURSOR_SHAPE, id, width, height, hotX, hotY, percent) + packed }
            is CursorLabel -> ByteBuffer.allocate(3).put(TYPE_CURSOR_LABEL)
                .putShort(message.sizePercent.coerceIn(CursorLabel.MIN_SIZE_PERCENT, CursorLabel.MAX_SIZE_PERCENT).toShort()).array() + rgb(message.fillRgb)
            is Ping -> byteArrayOf(TYPE_PING, message.id.toByte())
            is Pong -> byteArrayOf(TYPE_PONG, message.id.toByte())
            is CursorPosition -> ByteBuffer.allocate(5).put(TYPE_CURSOR_POSITION)
                .putShort(message.x.toU16Checked()).putShort(message.y.toU16Checked()).array()
            is ClipboardText -> byteArrayOf(TYPE_CLIPBOARD_TEXT) + message.text.toByteArray(Charsets.UTF_8)
            RequestClipboard -> byteArrayOf(TYPE_REQUEST_CLIPBOARD)
            is SetClipboardSync -> byteArrayOf(TYPE_SET_CLIPBOARD_SYNC, if (message.on) 1 else 0)
            is FileOffer -> ByteBuffer.allocate(13).put(TYPE_FILE_OFFER).putInt(message.id).putLong(message.size).array() +
                utf8WithLength(message.name)
            is SendFile -> ByteBuffer.allocate(9).put(TYPE_SEND_FILE).putLong(message.size).array() + utf8WithLength(message.name) +
                if (message.folder.isEmpty()) byteArrayOf() else utf8WithLength(message.folder)
            is ListFolder -> byteArrayOf(TYPE_LIST_FOLDER) + message.path.toByteArray(Charsets.UTF_8)
            is FolderEntries -> ByteBuffer.allocate(4).put(TYPE_FOLDER_ENTRIES).put(if (message.last) 1 else 0).putShort(message.entries.size.toU16Checked()).array() +
                message.entries.fold(byteArrayOf()) { all, e ->
                    all + ByteBuffer.allocate(17).put(e.kind.ordinal.toByte()).putLong(e.size).putLong(e.time).array() + utf8WithLength(e.name) + utf8WithLength(e.path)
                }
            is FetchPath -> byteArrayOf(TYPE_FETCH_PATH) + message.path.toByteArray(Charsets.UTF_8)
            is FetchFile -> ByteBuffer.allocate(5).put(TYPE_FETCH_FILE).putInt(message.id).array()
            FileAccepted -> byteArrayOf(TYPE_FILE_ACCEPTED)
            is FileRefused -> byteArrayOf(TYPE_FILE_REFUSED) + message.reason.toByteArray(Charsets.UTF_8)
            FileDone -> byteArrayOf(TYPE_FILE_DONE)
            RequestWindows -> byteArrayOf(TYPE_REQUEST_WINDOWS)
            is WindowList -> byteArrayOf(TYPE_WINDOW_LIST, message.windows.size.toUByteChecked()) +
                message.windows.fold(ByteArray(0)) { acc, w ->
                    acc + ByteBuffer.allocate(9).putInt(w.id.toInt()).putShort(w.width.toU16Checked()).putShort(w.height.toU16Checked())
                        .put(if (w.minimized) 1 else 0).array() + utf8WithLength(w.title) + utf8WithLength(w.program)
                }
            is StartWindowCast -> ByteBuffer.allocate(10).put(TYPE_START_WINDOW_CAST).putInt(message.windowId.toInt())
                .putShort(message.maxHeight.toU16Checked()).putShort(message.bitrateKbps.toU16Checked())
                .put(message.fps.toUByteChecked()).array()
            is WindowCastStarted -> ByteBuffer.allocate(9).put(TYPE_WINDOW_CAST_STARTED).putInt(message.windowId.toInt())
                .putShort(message.width.toU16Checked()).putShort(message.height.toU16Checked()).array() + utf8WithLength(message.title)
            is WindowState -> byteArrayOf(TYPE_WINDOW_STATE, message.state.code.toByte())
            is SetWindowInFront -> byteArrayOf(TYPE_SET_WINDOW_IN_FRONT, if (message.on) 1 else 0)
            is UnknownMessage -> throw IllegalArgumentException("An unknown message cannot be sent")
            is TouchFrame -> {
                require(message.contacts.size <= MAX_TOUCH_CONTACTS) { "Too many touch contacts" }
                val buffer = ByteBuffer.allocate(3 + message.contacts.size * 6).put(TYPE_TOUCH_FRAME)
                    .put(message.displayId.toUByteChecked()).put(message.contacts.size.toByte())
                for (c in message.contacts) {
                    buffer.put(c.id.toUByteChecked()).put(c.phase.code.toByte()).putShort(c.x.toU16Checked()).putShort(c.y.toU16Checked())
                }
                buffer.array()
            }
            is Announce -> ByteBuffer.allocate(3).put(TYPE_ANNOUNCE).putShort(message.port.toU16Checked()).array() +
                hash(message.fingerprint) + utf8WithLength(message.pcName)
        }
        require(body.size <= MAX_BODY_SIZE) { "Message too large for one frame" }
        return ByteBuffer.allocate(body.size + 2).putShort(body.size.toShort()).put(body).array()
    }

    /** Decodes one complete frame, including its length prefix. */
    fun decode(frame: ByteArray): Message {
        if (frame.size < 3 || ByteBuffer.wrap(frame).getShort().toInt() and 0xFFFF != frame.size - 2) {
            throw ProtocolException("Frame length does not match its prefix")
        }
        return decodeBody(frame.copyOfRange(2, frame.size))
    }

    /** Reads the next frame; returns null when the stream ends cleanly between frames. */
    fun readFrame(input: InputStream): Message? {
        val first = input.read()
        if (first < 0) return null
        val data = DataInputStream(input)
        try {
            val body = ByteArray((first shl 8) or data.readUnsignedByte())
            data.readFully(body)
            return decodeBody(body)
        } catch (e: EOFException) {
            throw ProtocolException("Stream ended inside a frame")
        }
    }

    private fun decodeBody(body: ByteArray): Message {
        if (body.isEmpty()) throw ProtocolException("Empty frame")
        val payload = ByteBuffer.wrap(body, 1, body.size - 1)
        val size = body.size - 1
        return when {
            body[0] == TYPE_HANDSHAKE && size == 5 && body.copyOfRange(1, 5).contentEquals(MAGIC) ->
                Handshake(body[5].toInt() and 0xFF)
            body[0] == TYPE_RELATIVE_MOVE && size == 4 ->
                RelativeMove(payload.getShort().toInt(), payload.getShort().toInt())
            body[0] == TYPE_MOVED_AT && size == 4 -> MovedAt(payload.readU32())
            body[0] == TYPE_BUTTON_DOWN && size == 1 -> ButtonDown(button(body[1]))
            body[0] == TYPE_BUTTON_UP && size == 1 -> ButtonUp(button(body[1]))
            body[0] == TYPE_TEXT_INPUT -> TextInput(utf8(payload))
            body[0] == TYPE_KEY_DOWN && size == 1 -> KeyDown(body[1].toInt() and 0xFF)
            body[0] == TYPE_KEY_UP && size == 1 -> KeyUp(body[1].toInt() and 0xFF)
            body[0] == TYPE_POPUP_MESSAGE -> decodePopup(payload)
            body[0] == TYPE_POPUP_REJECTED && size == 0 -> PopupRejected
            body[0] == TYPE_SCROLL && size == 4 -> Scroll(payload.getShort().toInt(), payload.getShort().toInt())
            body[0] == TYPE_ZOOM && size == 2 -> Zoom(payload.getShort().toInt())
            body[0] == TYPE_PAIR_REQUEST -> decodePairRequest(payload)
            body[0] == TYPE_PAIR_RESULT && size == 1 ->
                PairResult(PairOutcome.entries.firstOrNull { it.code == body[1].toInt() } ?: throw ProtocolException("Unknown pair result"))
            body[0] == TYPE_WELCOME -> decodeWelcome(payload)
            body[0] == TYPE_SET_DEVICE_NAME -> SetDeviceName(utf8(payload))
            body[0] == TYPE_HEARTBEAT && size == 0 -> Heartbeat
            body[0] == TYPE_DISCONNECTED && size == 1 -> Disconnected(
                DisconnectReason.entries.firstOrNull { it.code == body[1].toInt() } ?: throw ProtocolException("Unknown disconnect reason"),
            )
            body[0] == TYPE_ANNOUNCE -> decodeAnnounce(payload)
            body[0] == TYPE_DISPLAY_LIST -> decodeDisplayList(payload)
            body[0] == TYPE_REQUEST_DISPLAYS && size == 0 -> RequestDisplays
            body[0] == TYPE_START_CAST && size == 6 -> StartCast(
                payload.get().toInt() and 0xFF, payload.getShort().toInt() and 0xFFFF,
                payload.getShort().toInt() and 0xFFFF, payload.get().toInt() and 0xFF,
            )
            body[0] == TYPE_STOP_CAST && size == 0 -> StopCast
            body[0] == TYPE_CAST_STARTED && size == 5 -> CastStarted(
                payload.get().toInt() and 0xFF, payload.getShort().toInt() and 0xFFFF, payload.getShort().toInt() and 0xFFFF,
            )
            body[0] == TYPE_VIDEO_HELLO && size == 0 -> VideoHello
            body[0] == TYPE_CAST_STOPPED -> CastStopped(utf8(payload))
            body[0] == TYPE_TOUCH_FRAME -> decodeTouchFrame(payload, size)
            body[0] == TYPE_SET_CURSOR_MODE && size == 1 ->
                SetCursorMode(CursorMode.entries.firstOrNull { it.code == body[1].toInt() } ?: throw ProtocolException("Unknown cursor mode"))
            body[0] == TYPE_CURSOR_APPEARANCE && size in 8..9 && body[7] in 0..100 && (body[8].toInt() and 1.inv()) == 0 &&
                (size == 8 || (body[9].toInt() and 0xFF) in CursorAppearance.MIN_SIZE_PERCENT..CursorAppearance.MAX_SIZE_PERCENT) ->
                CursorAppearance(
                    rgbAt(body, 1), rgbAt(body, 4), body[7].toInt(), body[8].toInt() == 1,
                    if (size == 9) body[9].toInt() and 0xFF else 100,
                )
            body[0] == TYPE_FOLLOW_CURSOR && size == 1 && body[1] in 0..1 -> FollowCursor(body[1].toInt() == 1)
            body[0] == TYPE_DRAW_OWN_CURSOR && size == 1 && body[1] in 0..1 -> DrawOwnCursor(body[1].toInt() == 1)
            body[0] == TYPE_OWN_CURSOR && size == 11 -> {
                fun next() = payload.getShort().toInt() and 0xFFFF
                OwnCursor(next(), next(), next(), next(), next(), payload.get().toInt() and 0xFF)
            }
            body[0] == TYPE_DRAW_SYSTEM_CURSOR && size == 1 && body[1] in 0..1 -> DrawSystemCursor(body[1].toInt() == 1)
            body[0] == TYPE_SYSTEM_CURSOR_AT && size == 12 ->
                SystemCursorAt(payload.readU16(), payload.readU16(), payload.readU16(), payload.readU16(), payload.readU16(), payload.readU16())
            body[0] == TYPE_SYSTEM_CURSOR_SHAPE && size > 12 -> {
                val id = payload.readU16()
                val (width, height) = payload.readU16() to payload.readU16()
                if (width !in 1..SystemCursorShape.MAX_SIZE || height !in 1..SystemCursorShape.MAX_SIZE) throw ProtocolException("Malformed cursor shape")
                SystemCursorShape(id, width, height, payload.readU16(), payload.readU16(), payload.readU16(), ByteArray(payload.remaining()).also { payload.get(it) })
            }
            body[0] == TYPE_CURSOR_LABEL && size == 5 && payload.getShort(payload.position()) in CursorLabel.MIN_SIZE_PERCENT..CursorLabel.MAX_SIZE_PERCENT ->
                CursorLabel(payload.getShort().toInt(), rgbAt(body, 3))
            body[0] == TYPE_PING && size == 1 -> Ping(body[1].toInt() and 0xFF)
            body[0] == TYPE_PONG && size == 1 -> Pong(body[1].toInt() and 0xFF)
            body[0] == TYPE_CURSOR_POSITION && size == 4 ->
                CursorPosition(payload.getShort().toInt() and 0xFFFF, payload.getShort().toInt() and 0xFFFF)
            body[0] == TYPE_CLIPBOARD_TEXT -> ClipboardText(utf8(payload))
            body[0] == TYPE_REQUEST_CLIPBOARD && size == 0 -> RequestClipboard
            body[0] == TYPE_SET_CLIPBOARD_SYNC && size == 1 && body[1] in 0..1 -> SetClipboardSync(body[1].toInt() == 1)
            body[0] == TYPE_FILE_OFFER -> malformedOnUnderflow("file offer") {
                FileOffer(payload.getInt(), payload.getLong(), payload.readUtf8WithLength()).also { payload.requireEnd() }
            }
            body[0] == TYPE_SEND_FILE -> malformedOnUnderflow("file") {
                SendFile(payload.getLong(), payload.readUtf8WithLength(), if (payload.hasRemaining()) payload.readUtf8WithLength() else "").also { payload.requireEnd() }
            }
            body[0] == TYPE_LIST_FOLDER -> ListFolder(utf8(payload))
            body[0] == TYPE_FOLDER_ENTRIES -> decodeFolderEntries(payload)
            body[0] == TYPE_FETCH_PATH && size > 0 -> FetchPath(utf8(payload))
            body[0] == TYPE_FETCH_FILE && size == 4 -> FetchFile(payload.getInt())
            body[0] == TYPE_FILE_ACCEPTED && size == 0 -> FileAccepted
            body[0] == TYPE_FILE_REFUSED -> FileRefused(utf8(payload))
            body[0] == TYPE_FILE_DONE && size == 0 -> FileDone
            body[0] == TYPE_REQUEST_WINDOWS && size == 0 -> RequestWindows
            body[0] == TYPE_WINDOW_LIST -> decodeWindowList(payload)
            body[0] == TYPE_START_WINDOW_CAST && size == 9 -> StartWindowCast(
                payload.readU32(), payload.readU16(), payload.readU16(), payload.get().toInt() and 0xFF,
            )
            body[0] == TYPE_WINDOW_CAST_STARTED -> malformedOnUnderflow("window cast") {
                WindowCastStarted(payload.readU32(), payload.readU16(), payload.readU16(), payload.readUtf8WithLength()).also { payload.requireEnd() }
            }
            body[0] == TYPE_WINDOW_STATE && size == 1 && WindowCondition.entries.any { it.code == body[1].toInt() } ->
                WindowState(WindowCondition.entries.first { it.code == body[1].toInt() })
            body[0] == TYPE_SET_WINDOW_IN_FRONT && size == 1 && body[1] in 0..1 -> SetWindowInFront(body[1].toInt() == 1)
            body[0].toInt() and 0xFF !in KNOWN_TYPES -> UnknownMessage(body[0].toInt() and 0xFF)
            else -> throw ProtocolException("Malformed or unknown message type 0x%02X".format(body[0]))
        }
    }

    /** Upper bound of UTF-8 bytes a 弹窗消息's title plus content may take so it fits in one frame. */
    const val MAX_POPUP_TEXT_BYTES = MAX_BODY_SIZE - 10

    private fun encodePopup(popup: PopupMessage): ByteArray {
        val title = popup.title.toByteArray(Charsets.UTF_8)
        val content = popup.content.toByteArray(Charsets.UTF_8)
        return ByteBuffer.allocate(10 + title.size + content.size)
            .put(TYPE_POPUP_MESSAGE)
            .put(if (popup.fullScreen) POPUP_FLAG_FULL_SCREEN.toByte() else 0)
            .putShort(popup.fontSize.toU16Checked())
            .putShort((popup.autoCloseSeconds ?: 0).toU16Checked())
            .putShort(title.size.toU16Checked()).put(title)
            .putShort(content.size.toU16Checked()).put(content)
            .array()
    }

    private fun decodePopup(payload: ByteBuffer): PopupMessage {
        try {
            val flags = payload.get().toInt() and 0xFF
            val fontSize = payload.getShort().toInt() and 0xFFFF
            val autoClose = payload.getShort().toInt() and 0xFFFF
            val title = payload.readUtf8WithLength()
            val content = payload.readUtf8WithLength()
            if (flags and POPUP_FLAG_FULL_SCREEN.inv() != 0 || fontSize == 0 || payload.hasRemaining()) {
                throw ProtocolException("Malformed popup message")
            }
            return PopupMessage(title, content, fontSize, autoClose.takeIf { it != 0 }, flags == POPUP_FLAG_FULL_SCREEN)
        } catch (e: java.nio.BufferUnderflowException) {
            throw ProtocolException("Malformed popup message")
        }
    }

    private fun decodePairRequest(payload: ByteBuffer): PairRequest = malformedOnUnderflow("pair request") {
        val method = payload.get().toInt().let { code -> PairMethod.entries.firstOrNull { it.code == code } }
            ?: throw ProtocolException("Unknown pair method")
        val proof = payload.readHash()
        val name = payload.readUtf8WithLength()
        if (payload.hasRemaining()) throw ProtocolException("Malformed pair request")
        PairRequest(method, proof, name)
    }

    private fun decodeWelcome(payload: ByteBuffer): Welcome = malformedOnUnderflow("welcome") {
        val flags = payload.get().toInt() and 0xFF
        val name = payload.readUtf8WithLength()
        if (flags and WELCOME_FLAG_PAIRED.inv() != 0 || payload.hasRemaining()) throw ProtocolException("Malformed welcome")
        Welcome(flags == WELCOME_FLAG_PAIRED, name)
    }

    private fun shorts(type: Byte, vararg values: Int): ByteArray =
        ByteBuffer.allocate(1 + values.size * 2).put(type).also { buffer -> values.forEach { buffer.putShort(it.toU16Checked()) } }.array()

    private fun rgb(value: Int) = byteArrayOf((value shr 16).toByte(), (value shr 8).toByte(), value.toByte())

    private fun rgbAt(body: ByteArray, at: Int) =
        (body[at].toInt() and 0xFF shl 16) or (body[at + 1].toInt() and 0xFF shl 8) or (body[at + 2].toInt() and 0xFF)

    private fun decodeTouchFrame(payload: ByteBuffer, size: Int): TouchFrame {
        if (size < 2) throw ProtocolException("Malformed touch frame")
        val displayId = payload.get().toInt() and 0xFF
        val count = payload.get().toInt() and 0xFF
        if (count > MAX_TOUCH_CONTACTS || size != 2 + count * 6) throw ProtocolException("Malformed touch frame")
        return TouchFrame(displayId, List(count) {
            val id = payload.get().toInt() and 0xFF
            val phase = payload.get().toInt().let { code -> TouchPhase.entries.firstOrNull { it.code == code } }
            if (id >= MAX_TOUCH_CONTACTS || phase == null) throw ProtocolException("Malformed touch contact")
            TouchContact(id, phase, payload.getShort().toInt() and 0xFFFF, payload.getShort().toInt() and 0xFFFF)
        })
    }

    private fun decodeDisplayList(payload: ByteBuffer): DisplayList = malformedOnUnderflow("display list") {
        val count = payload.get().toInt() and 0xFF
        val displays = List(count) {
            val id = payload.get().toInt() and 0xFF
            val width = payload.getShort().toInt() and 0xFFFF
            val height = payload.getShort().toInt() and 0xFFFF
            val flags = payload.get().toInt() and 0xFF
            if (flags and 1.inv() != 0) throw ProtocolException("Malformed display list")
            DisplayInfo(id, payload.readUtf8WithLength(), width, height, flags == 1)
        }
        if (payload.hasRemaining()) throw ProtocolException("Malformed display list")
        DisplayList(displays)
    }

    private fun decodeWindowList(payload: ByteBuffer): WindowList = malformedOnUnderflow("window list") {
        val windows = List(payload.get().toInt() and 0xFF) {
            val id = payload.readU32()
            val width = payload.readU16()
            val height = payload.readU16()
            val flags = payload.get().toInt() and 0xFF
            if (flags and 1.inv() != 0) throw ProtocolException("Malformed window list")
            WindowInfo(id, payload.readUtf8WithLength(), payload.readUtf8WithLength(), width, height, flags == 1)
        }
        payload.requireEnd()
        WindowList(windows)
    }

    private fun decodeFolderEntries(payload: ByteBuffer): FolderEntries = malformedOnUnderflow("folder entries") {
        val last = payload.get().toInt()
        if (last !in 0..1) throw ProtocolException("Malformed folder entries")
        val entries = List(payload.readU16()) {
            val kind = PcEntryKind.entries.getOrNull(payload.get().toInt()) ?: throw ProtocolException("Malformed folder entries")
            val size = payload.getLong()
            val time = payload.getLong()
            PcEntry(kind, payload.readUtf8WithLength(), size, time, payload.readUtf8WithLength())
        }
        payload.requireEnd()
        FolderEntries(last == 1, entries)
    }

    private fun decodeAnnounce(payload: ByteBuffer): Announce = malformedOnUnderflow("announce") {
        val port = payload.getShort().toInt() and 0xFFFF
        val fingerprint = payload.readHash()
        val name = payload.readUtf8WithLength()
        if (payload.hasRemaining()) throw ProtocolException("Malformed announce")
        Announce(port, fingerprint, name)
    }

    private inline fun <T> malformedOnUnderflow(what: String, block: () -> T): T = try {
        block()
    } catch (e: java.nio.BufferUnderflowException) {
        throw ProtocolException("Malformed $what")
    }

    private fun ByteBuffer.readHash(): String {
        val bytes = ByteArray(HASH_LENGTH)
        get(bytes)
        return bytes.toHex()
    }

    private fun hash(hex: String): ByteArray {
        val bytes = hex.hexToBytes()
        require(bytes.size == HASH_LENGTH) { "Expected $HASH_LENGTH bytes of hex, got ${bytes.size}" }
        return bytes
    }

    private fun utf8WithLength(text: String): ByteArray {
        val bytes = text.toByteArray(Charsets.UTF_8)
        return ByteBuffer.allocate(2).putShort(bytes.size.toU16Checked()).array() + bytes
    }

    private fun ByteBuffer.readUtf8WithLength(): String {
        val bytes = ByteArray(getShort().toInt() and 0xFFFF)
        get(bytes)
        return utf8(ByteBuffer.wrap(bytes))
    }

    private fun ByteBuffer.readU16(): Int = getShort().toInt() and 0xFFFF

    private fun ByteBuffer.readU32(): Long = getInt().toLong() and 0xFFFFFFFFL

    private fun ByteBuffer.requireEnd() {
        if (hasRemaining()) throw ProtocolException("Malformed message: ${remaining()} bytes too many")
    }

    private fun button(code: Byte) =
        MouseButton.entries.firstOrNull { it.code == code.toInt() } ?: throw ProtocolException("Unknown button $code")

    private fun utf8(bytes: ByteBuffer): String = try {
        Charsets.UTF_8.newDecoder()
            .onMalformedInput(CodingErrorAction.REPORT)
            .onUnmappableCharacter(CodingErrorAction.REPORT)
            .decode(bytes).toString()
    } catch (e: CharacterCodingException) {
        throw ProtocolException("Text is not valid UTF-8")
    }

    private fun Int.toShortChecked(): Short {
        require(this in Short.MIN_VALUE..Short.MAX_VALUE) { "$this does not fit in i16" }
        return toShort()
    }

    private fun Int.toU16Checked(): Short {
        require(this in 0..0xFFFF) { "$this does not fit in u16" }
        return toShort()
    }

    private fun Int.toUByteChecked(): Byte {
        require(this in 0..255) { "$this does not fit in u8" }
        return toByte()
    }
}

package top.xueshg.mousesar.core.protocol

import java.nio.ByteBuffer
import java.util.zip.DataFormatException
import java.util.zip.Inflater

/** A protocol message between 手机端 and 电脑端. Byte layout: protocol/golden-samples.txt. */
sealed interface Message

data class Handshake(val version: Int) : Message

data class RelativeMove(val dx: Int, val dy: Int) : Message

/** When the finger made the [RelativeMove] that follows, by the 手机端's own clock: [millis] starts over at 2^32. */
data class MovedAt(val millis: Long) : Message

data class ButtonDown(val button: MouseButton) : Message

data class ButtonUp(val button: MouseButton) : Message

/** Text typed on the 手机端 input method; the 电脑端 enters it as Unicode characters. */
data class TextInput(val text: String) : Message

/** Keyboard key pressed; [key] is a Windows virtual-key code (VK_*). */
data class KeyDown(val key: Int) : Message

/** Keyboard key released; [key] is a Windows virtual-key code (VK_*). */
data class KeyUp(val key: Int) : Message

/** 弹窗消息 sent to the 电脑端. [autoCloseSeconds] null means it stays until dismissed. */
data class PopupMessage(
    val title: String,
    val content: String,
    val fontSize: Int,
    val autoCloseSeconds: Int?,
    val fullScreen: Boolean,
) : Message

/** The 电脑端 has turned off receiving 弹窗消息. */
data object PopupRejected : Message
/** Wheel scroll in Windows wheel units (120 = one notch). [dy] > 0 scrolls up, [dx] > 0 scrolls right. */
data class Scroll(val dx: Int, val dy: Int) : Message

/** 心跳: the 手机端 sends one every few seconds and the 电脑端 answers each, so both notice a dead link. */
data object Heartbeat : Message

/** Sent right before the 电脑端 drops this 手机端 on purpose: do not reconnect on its own. */
data class Disconnected(val reason: DisconnectReason) : Message

/** A display of the 电脑端 that can be cast. */
data class DisplayInfo(val id: Int, val name: String, val width: Int, val height: Int, val primary: Boolean)

/** The 电脑端's displays, answering [RequestDisplays]. */
data class DisplayList(val displays: List<DisplayInfo>) : Message

/** Asks for the [DisplayList]. */
data object RequestDisplays : Message

/**
 * Starts 投屏 of a display, or switches an ongoing one to new settings. [maxHeight] 0 keeps the native resolution;
 * [bitrateKbps] 0 lets the 电脑端 adapt bitrate and resolution to the network.
 */
data class StartCast(val displayId: Int, val maxHeight: Int, val bitrateKbps: Int, val fps: Int) : Message

data object StopCast : Message

/** The 投屏 is set up: open (or keep) the video connection. Width and height are the display's own. */
data class CastStarted(val displayId: Int, val width: Int, val height: Int) : Message

/** First frame on a video connection, instead of a handshake. */
data object VideoHello : Message

/** The 投屏 could not start or has ended on the 电脑端's side. */
data class CastStopped(val reason: String) : Message

/**
 * 触屏输入: every finger currently on the 投屏 picture, sent whenever any of them goes down, moves or lifts.
 * Coordinates are fractions of the display, 0..65535 from its left/top edge to its right/bottom edge.
 */
data class TouchFrame(val displayId: Int, val contacts: List<TouchContact>) : Message

/** One finger; [id] (0..9) stays the same while it touches. */
data class TouchContact(val id: Int, val phase: TouchPhase, val x: Int, val y: Int)

enum class TouchPhase(val code: Int) { Down(0), Move(1), Up(2) }

/** 光标模式 of this 手机端: [CursorMode.Takeover] drives the system cursor, [CursorMode.Independent] its own. */
data class SetCursorMode(val mode: CursorMode) : Message

enum class CursorMode(val code: Int) { Takeover(0), Independent(1) }

/**
 * How this 手机端's 独立光标 looks: edge and glow colours as 0xRRGGBB, glow strength 0..100, whether the device name
 * label shows, and the 光标大小 in percent of the normal size. The fill is always black.
 */
data class CursorAppearance(
    val edgeRgb: Int, val glowRgb: Int, val glowStrength: Int, val showLabel: Boolean, val sizePercent: Int = 100,
) : Message {
    companion object {
        const val MIN_SIZE_PERCENT = 50
        const val MAX_SIZE_PERCENT = 250

        /** Codex-like: white edge, blue glow, name label on. */
        val Default = CursorAppearance(0xFFFFFF, 0x1C94FF, 70, true)
    }
}

/**
 * How the name label beside this 手机端's 独立光标 looks: its size in percent of the normal one, the 光标大小 already in it
 * where it is to go along, and what it is filled with, as 0xRRGGBB.
 */
data class CursorLabel(val sizePercent: Int, val fillRgb: Int = DEFAULT_FILL) : Message {
    companion object {
        const val MIN_SIZE_PERCENT = 25
        const val MAX_SIZE_PERCENT = 500
        const val DEFAULT_FILL = 0x121216
    }
}

/** During 投屏: whether the 电脑端 should keep telling where this phone's cursor is, so the picture can go along with it. */
data class FollowCursor(val on: Boolean) : Message

/** Where this phone's cursor (its 独立光标, or the system's) is on the cast display, as fractions 0..65535. */
data class CursorPosition(val x: Int, val y: Int) : Message

/**
 * During 投屏: whether this 手机端 draws its 独立光标 itself, over the picture, where the finger has already moved it
 * instead of where it was when the picture was made. The 电脑端 then leaves it out of the picture and sends [OwnCursor].
 */
data class DrawOwnCursor(val on: Boolean) : Message

/**
 * This 手机端's 独立光标, in pixels of the display or window it watches ([width] × [height]). [moves]: how many
 * [RelativeMove] of this connection are in it, modulo 65536; later ones go on top. [style]: which
 * [CursorStyle], or [NOTHING_TO_DRAW].
 */
data class OwnCursor(val x: Int, val y: Int, val width: Int, val height: Int, val moves: Int, val style: Int) : Message {
    companion object {
        /** It is on another display, or in the picture after all (others watch as well). */
        const val NOTHING_TO_DRAW = 255
    }
}

/**
 * Whether this 手机端 draws the system cursor itself while it casts a display in 接管光标. The 电脑端 then leaves it out of the
 * picture and sends [SystemCursorAt] and [SystemCursorShape]. Sent before the cast starts, each time: the 电脑端 then sends the looks
 * anew.
 */
data class DrawSystemCursor(val on: Boolean) : Message

/**
 * The system cursor, in pixels of the display that is cast ([width] × [height]). [moves]: as in [OwnCursor]. [shape]: which
 * [SystemCursorShape], or 0: nothing to draw.
 */
data class SystemCursorAt(val x: Int, val y: Int, val width: Int, val height: Int, val moves: Int, val shape: Int) : Message

/**
 * What a system cursor looks like; the last [KEPT] are kept here. [hotX], [hotY]: the spot it points with, in its picture.
 * [percent]: how big one of its pixels is on the screen, in percent of one there. [packed]: zlib, its pixels from the top
 * left, 4 bytes each, ARGB, the colour not multiplied with the alpha.
 */
class SystemCursorShape(
    val id: Int, val width: Int, val height: Int, val hotX: Int, val hotY: Int, val percent: Int, val packed: ByteArray,
) : Message {
    /** Its pixels as Android's colours, row by row; null when they are not what was announced. */
    fun pixels(): IntArray? {
        val bytes = ByteArray(width * height * 4)
        val inflater = Inflater()
        try {
            inflater.setInput(packed)
            var at = 0
            while (at < bytes.size) {
                val read = inflater.inflate(bytes, at, bytes.size - at)
                if (read == 0) return null
                at += read
            }
        } catch (_: DataFormatException) {
            return null
        } finally {
            inflater.end()
        }
        return IntArray(width * height).also { ByteBuffer.wrap(bytes).asIntBuffer().get(it) }
    }

    private val all get() = listOf(id, width, height, hotX, hotY, percent, packed.asList())

    override fun equals(other: Any?) = other is SystemCursorShape && all == other.all

    override fun hashCode() = all.hashCode()

    override fun toString() = "SystemCursorShape($all)"

    companion object {
        const val KEPT = 64
        const val MAX_SIZE = 512
    }
}

/** What the cursor says about the spot it is on; the 电脑端 has the same, in the same order (and a few that show as the arrow). */
enum class CursorStyle {
    Arrow, IBeam, Wait, Cross, UpArrow, SizeNWSE, SizeNESW, SizeWE, SizeNS, SizeAll, No, Hand, AppStarting, Help, Pin, Person;

    companion object {
        fun of(style: Int) = entries.getOrElse(style) { Arrow }
    }
}

/** Asks for a [Pong] with the same number, to see how long that takes. */
data class Ping(val id: Int) : Message

data class Pong(val id: Int) : Message

/** 剪贴板互传: puts this text on the other side's clipboard. Empty from the 电脑端: there is nothing to give. */
data class ClipboardText(val text: String) : Message

/** Asks the 电脑端 for what is on its clipboard: answered with [ClipboardText], or [FileOffer]s. */
data object RequestClipboard : Message

/** Whether the 电脑端 sends its clipboard text along whenever it changes. */
data class SetClipboardSync(val on: Boolean) : Message

/** The 电脑端 has a file for this phone; fetch it with [FetchFile] on a connection of its own. */
data class FileOffer(val id: Int, val size: Long, val name: String) : Message

/**
 * First frame of a file connection, phone to PC: this file follows. [size] is -1 when not known. 浏览磁盘: it goes to
 * [folder]; empty means where received files go.
 */
data class SendFile(val size: Long, val name: String, val folder: String = "") : Message

/** First frame of a file connection: give me the file of that [FileOffer]. */
data class FetchFile(val id: Int) : Message

data object FileAccepted : Message

data class FileRefused(val reason: String) : Message

/** The file arrived whole and is stored. */
data object FileDone : Message

/** 浏览磁盘, first frame on a connection of its own: what is in this folder? Empty asks for the drives and usual folders. */
data class ListFolder(val path: String) : Message

enum class PcEntryKind { File, Folder, Drive, Place }

/**
 * Something in a folder of the 电脑端, or among its drives. [size] is a file's, or what is free on a drive; [time] is when
 * it was changed, in Unix seconds. Only drives and places (usual folders, such as 桌面) carry their [path].
 */
data class PcEntry(val kind: PcEntryKind, val name: String, val size: Long = 0, val time: Long = 0, val path: String = "")

/** Part of the answer to [ListFolder], in no particular order. */
data class FolderEntries(val last: Boolean, val entries: List<PcEntry>) : Message

/** 浏览磁盘, first frame of a file connection: give me this file. Goes on as after [FetchFile]. */
data class FetchPath(val path: String) : Message

/** 单独控制窗口: asks for the [WindowList]. */
data object RequestWindows : Message

/** A program's window that can be controlled on its own. */
data class WindowInfo(val id: Long, val title: String, val program: String, val width: Int, val height: Int, val minimized: Boolean)

/** The windows open on the 电脑端, front to back. */
data class WindowList(val windows: List<WindowInfo>) : Message

/**
 * 单独控制窗口: 投屏 of just this window; from then on all input goes to it alone, until the cast stops or another begins.
 * The settings are those of [StartCast].
 */
data class StartWindowCast(val windowId: Long, val maxHeight: Int, val bitrateKbps: Int, val fps: Int) : Message

/** The window's 投屏 is set up, like [CastStarted]. */
data class WindowCastStarted(val windowId: Long, val width: Int, val height: Int, val title: String) : Message

/** Something about the controlled window that its user should know; sent whenever it changes. */
data class WindowState(val state: WindowCondition) : Message

enum class WindowCondition(val code: Int) {
    Normal(0),

    /** Minimized at the PC: its picture stands still until the cast is started again. */
    Minimized(1),

    /** The program did not take input in the background: it has to come to the front ([SetWindowInFront]). */
    IgnoresInput(2),
}

/** Whether the controlled window should come to the front and get real mouse and keyboard input. */
data class SetWindowInFront(val on: Boolean) : Message

/** A message of a type this version does not know: from a newer 电脑端, to be ignored. */
data class UnknownMessage(val type: Int) : Message

enum class DisconnectReason(val code: Int) {
    /** The user disconnected this 手机端 from the 电脑端's main window. */
    ByUser(0),

    /** 一键断开. */
    All(1),

    /** The user removed this 手机端's pairing: forget the 电脑端. */
    Removed(2),
}

/** Zoom, equivalent to Ctrl + wheel by [delta] wheel units. Positive zooms in. */
data class Zoom(val delta: Int) : Message

/**
 * 配对请求 from an unpaired 手机端. [proof] is the 32-byte pairing proof as lowercase hex
 * (protocol/pairing-samples.txt); [deviceName] is how the 电脑端 will show this 手机端.
 */
data class PairRequest(val method: PairMethod, val proof: String, val deviceName: String) : Message

/** The 电脑端's answer to a [PairRequest]. */
data class PairResult(val result: PairOutcome) : Message

/** The 电脑端's reply to a valid handshake: whether this 手机端 is already paired, and the 电脑端's name. */
data class Welcome(val paired: Boolean, val pcName: String) : Message

/**
 * The name the 电脑端 shows for this 手机端 (cursor label, device lists). Sent after every handshake of a paired
 * phone and whenever the user changes it.
 */
data class SetDeviceName(val name: String) : Message

/** UDP 广播 announcing a running 电脑端; [fingerprint] is its certificate's SHA-256 as lowercase hex. */
data class Announce(val port: Int, val fingerprint: String, val pcName: String) : Message

enum class PairMethod(val code: Int) { QrCode(0), Pin(1) }

enum class PairOutcome(val code: Int) { Accepted(0), Rejected(1), WrongCode(2) }

enum class MouseButton(val code: Int) { Left(0), Right(1), Middle(2) }

class ProtocolException(message: String) : Exception(message)

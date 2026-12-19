package top.xueshg.mousesar.core.protocol

/** A protocol message between 手机端 and 电脑端. Byte layout: protocol/golden-samples.txt. */
sealed interface Message

data class Handshake(val version: Int) : Message

data class RelativeMove(val dx: Int, val dy: Int) : Message

data class ButtonDown(val button: MouseButton) : Message

data class ButtonUp(val button: MouseButton) : Message

/** Wheel scroll in Windows wheel units (120 = one notch). [dy] > 0 scrolls up, [dx] > 0 scrolls right. */
data class Scroll(val dx: Int, val dy: Int) : Message

/** Zoom, equivalent to Ctrl + wheel by [delta] wheel units. Positive zooms in. */
data class Zoom(val delta: Int) : Message

enum class MouseButton(val code: Int) { Left(0), Right(1), Middle(2) }

class ProtocolException(message: String) : Exception(message)

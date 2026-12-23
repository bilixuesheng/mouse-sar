package top.xueshg.mousesar.core.gesture

import top.xueshg.mousesar.core.protocol.ButtonDown
import top.xueshg.mousesar.core.protocol.ButtonUp
import top.xueshg.mousesar.core.protocol.KeyDown
import top.xueshg.mousesar.core.protocol.KeyUp
import top.xueshg.mousesar.core.protocol.Message
import top.xueshg.mousesar.core.protocol.MouseButton
import top.xueshg.mousesar.core.protocol.RelativeMove
import top.xueshg.mousesar.core.protocol.Scroll
import top.xueshg.mousesar.core.protocol.Zoom
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.max

enum class TouchAction { Down, Move, Up }

/** One touch sample in touch-area pixels; [timeMillis] is any monotonic clock. */
data class TouchEvent(val pointerId: Int, val action: TouchAction, val x: Float, val y: Float, val timeMillis: Long)

/**
 * 手势识别器: turns the 触控板 touch event sequence into protocol messages.
 * Pure Kotlin, no Android framework classes.
 *
 * A contact runs from the first finger down to the last finger up. One finger moves the cursor and taps
 * left-click. Tap, touch again and slide (or keep still) holds the left button until that finger lifts: a drag; two
 * quick taps double-click. To tell these apart a tap's click waits [tapDragMillis] for a second touch: clicking
 * first would make Windows take the drag that follows for a double click. So [onTime] must be called at [deadline]. Two fingers tap right-click and slide to
 * scroll; with [naturalScroll] the content follows the fingers, like a Windows precision touchpad by default.
 * Two fingers spreading or pinching zoom (Ctrl + wheel) in whole wheel notches.
 *
 * Three fingers: tap is a middle click; swiping up opens Task View (Win+Tab), down shows the desktop (Win+D);
 * swiping left or right holds Alt and steps through windows with Tab / Shift+Tab, one step every
 * [swipeStepPx], for as long as the fingers stay down; lifting a finger releases Alt and picks the window.
 * Four fingers swiping left or right switch virtual desktop (Ctrl+Win+Right / Left); the desktops follow the
 * fingers, so swiping left brings in the desktop on the right.
 *
 * @param tapSlop max finger travel (px) for a touch to still count as a tap.
 * @param tapTimeoutMillis max contact duration for a tap.
 * @param tapDrag 双击按住拖动; off, a tap clicks at once and touching again just moves the cursor.
 * @param tapDragMillis max gap between a tap's lift and the next touch for that touch to drag, and how long that touch
 *   has to keep still to hold the button without sliding.
 * @param scrollUnitsPerPx wheel units (120 = one notch) per pixel of two-finger travel.
 * @param zoomStepPx change in finger distance (px) for one zoom notch.
 * @param swipeStepPx three/four-finger travel (px) that commits a swipe, and between two window switches.
 * @param sensitivity 光标灵敏度: cursor travel per finger travel.
 * @param naturalScroll 自然滚动: the content follows the fingers; off, two fingers moving down scroll down.
 * @param acceleration pointer acceleration: slow strokes move the cursor at [sensitivity], fast ones up to
 *   (1 + acceleration) times that, for precise aiming and quick crossing alike. 0 turns it off.
 * @param onFeel called when a tap or the start of a drag is recognized, for the phone to vibrate: a tap's messages come
 *   too late to be felt with the finger.
 */
class GestureRecognizer(
    private val tapSlop: Float = 24f,
    private val tapTimeoutMillis: Long = 250,
    private val tapDrag: Boolean = true,
    private val tapDragMillis: Long = 200,
    private val scrollUnitsPerPx: Float = 1.5f,
    private val zoomStepPx: Float = 60f,
    private val swipeStepPx: Float = 80f,
    private val sensitivity: Float = 1f,
    private val naturalScroll: Boolean = true,
    private val acceleration: Float = 0f,
    private val onFeel: () -> Unit = {},
) {
    private class Finger(val downX: Float, val downY: Float, var x: Float, var y: Float, var time: Long) {
        /** In pixels per millisecond. */
        var speed = 0f
            private set
        private var travelled = 0f
        private var since = 0L

        /**
         * Touchscreens report up to every 2 ms, in whole milliseconds and pixels: too little to tell a speed from, so it is
         * worked out over [SPEED_MILLIS] at a time.
         */
        fun measure(distance: Float, millis: Long) {
            travelled += distance
            since += millis
            speed = if (since >= SPEED_MILLIS || speed == 0f) travelled / since.coerceAtLeast(SPEED_MILLIS) else speed
            if (since >= SPEED_MILLIS) { travelled = 0f; since = 0 }
        }
    }

    private enum class Mode {
        /** One finger moving the cursor. */
        Cursor,

        /** Touched again right after a tap: becomes a drag when it slides or stays, a double click when it lifts. */
        TapAgain,

        /** One finger moving the cursor with the left button held; extra fingers are ignored. */
        Drag,

        /** Exactly two fingers down, not yet travelled far enough to tell what they do. */
        TwoFinger,

        /** Two fingers scrolling. */
        Scroll,

        /** Two fingers zooming. */
        Zoom,

        /** Exactly three fingers down, not yet travelled far enough to tell the swipe direction. */
        ThreeFinger,

        /** Three fingers swiping sideways with Alt held on the 电脑端; extra fingers are ignored. */
        SwitchWindow,

        /** Exactly four fingers down, not yet travelled far enough to tell the swipe direction. */
        FourFinger,

        /** Nothing more to recognize until every finger lifts. */
        Done,
    }

    private val fingers = LinkedHashMap<Int, Finger>()
    private var mode = Mode.Cursor
    private var contactStart = 0L
    private var maxFingers = 0
    /** Set once the contact can no longer be a tap: a finger travelled beyond the slop, or it scrolled or zoomed. */
    private var tapCancelled = false

    /** A tap whose click has not been sent yet, as a second touch may follow. */
    private var clickWaiting = false

    /** When the last left click by a tap ended. */
    private var tappedAt = Long.MIN_VALUE / 2

    /**
     * This touch may be the second tap of a double click: the cursor waits until it is clearly no tap, as Windows only
     * takes two clicks at the same place for a double click.
     */
    private var steady = false

    /** When [onTime] is next needed, on the clock of [TouchEvent.timeMillis]; null when only touches matter. */
    var deadline: Long? = null
        private set

    private var remainderX = 0f
    private var remainderY = 0f
    private var lastCentroidX = 0f
    private var lastCentroidY = 0f
    private var startDistance = 0f
    private var zoomNotchesSent = 0
    private var originX = 0f
    private var originY = 0f
    private var windowSteps = 0

    fun onTouch(event: TouchEvent): List<Message> {
        val due = onTime(event.timeMillis)
        if (event.action == TouchAction.Down) return due + down(event)
        val finger = fingers[event.pointerId] ?: return due
        val moved = move(finger, event)
        return due + if (event.action == TouchAction.Up) moved + up(event) else moved
    }

    /** Time has passed without a touch: sends the click that was waiting, or presses the button for a drag. */
    fun onTime(nowMillis: Long): List<Message> {
        if (nowMillis < (deadline ?: return emptyList())) return emptyList()
        return if (mode == Mode.TapAgain) startDrag() else sendWaitingClick()
    }

    /** The touch area goes away: lets go of whatever this recognizer still holds down on the 电脑端. */
    fun cancel(): List<Message> {
        val held = when (mode) {
            Mode.Drag -> listOf(ButtonUp(MouseButton.Left))
            Mode.SwitchWindow -> listOf(KeyUp(VK_MENU))
            else -> emptyList()
        }
        fingers.clear()
        mode = Mode.Cursor
        return sendWaitingClick() + held
    }

    private fun sendWaitingClick(): List<Message> {
        deadline = null
        if (!clickWaiting) return emptyList()
        clickWaiting = false
        return click(MouseButton.Left)
    }

    /** The tap before was the start of this drag, not a click of its own. */
    private fun startDrag(): List<Message> {
        clickWaiting = false
        deadline = null
        mode = Mode.Drag
        onFeel()
        return listOf(ButtonDown(MouseButton.Left))
    }

    private fun down(event: TouchEvent): List<Message> {
        val finger = Finger(event.x, event.y, event.x, event.y, event.timeMillis)
        if (fingers.isEmpty()) {
            fingers[event.pointerId] = finger
            contactStart = event.timeMillis
            maxFingers = 1
            tapCancelled = false
            remainderX = 0f; remainderY = 0f
            mode = if (clickWaiting) Mode.TapAgain else Mode.Cursor
            deadline = if (clickWaiting) event.timeMillis + tapDragMillis else null
            steady = event.timeMillis - tappedAt <= DOUBLE_CLICK_MILLIS
            return emptyList()
        }
        if (mode == Mode.Drag || mode == Mode.SwitchWindow) return emptyList()
        // Another finger: the tap before was a click after all, and this is some other gesture.
        val click = if (mode == Mode.TapAgain) sendWaitingClick().also { mode = Mode.Cursor } else emptyList()
        fingers[event.pointerId] = finger
        maxFingers = max(maxFingers, fingers.size)
        mode = when {
            fingers.size == 2 && mode == Mode.Cursor -> Mode.TwoFinger
            fingers.size == 3 && mode == Mode.TwoFinger -> Mode.ThreeFinger
            fingers.size == 4 && mode == Mode.ThreeFinger -> Mode.FourFinger
            else -> Mode.Done
        }
        when (mode) {
            Mode.TwoFinger -> {
                lastCentroidX = centroidX(); lastCentroidY = centroidY()
                remainderX = 0f; remainderY = 0f
                startDistance = distance()
                zoomNotchesSent = 0
            }
            Mode.ThreeFinger, Mode.FourFinger -> {
                originX = centroidX(); originY = centroidY()
            }
            else -> Unit
        }
        return click
    }

    private fun move(finger: Finger, event: TouchEvent): List<Message> {
        val dx = event.x - finger.x
        val dy = event.y - finger.y
        finger.measure(hypot(dx, dy), event.timeMillis - finger.time)
        finger.x = event.x; finger.y = event.y; finger.time = event.timeMillis
        if (hypot(finger.x - finger.downX, finger.y - finger.downY) > tapSlop) tapCancelled = true
        return when (mode) {
            Mode.Cursor, Mode.Drag, Mode.TapAgain -> {
                if (mode == Mode.Drag || mode == Mode.Cursor && !steady) return moveCursor(dx, dy, finger.speed)
                if (!tapCancelled) return emptyList()
                // Pressed where the cursor was, then everything the finger travelled so far.
                steady = false
                val press = if (mode == Mode.TapAgain) startDrag() else emptyList()
                press + moveCursor(finger.x - finger.downX, finger.y - finger.downY, finger.speed)
            }
            Mode.TwoFinger -> {
                mode = when {
                    abs(distance() - startDistance) > tapSlop -> Mode.Zoom
                    hypot(centroidX() - lastCentroidX, centroidY() - lastCentroidY) > tapSlop -> Mode.Scroll
                    else -> Mode.TwoFinger
                }
                if (mode != Mode.TwoFinger) tapCancelled = true
                when (mode) {
                    Mode.Scroll -> scroll()
                    Mode.Zoom -> zoom()
                    else -> emptyList()
                }
            }
            Mode.Scroll -> scroll()
            Mode.Zoom -> zoom()
            Mode.ThreeFinger -> threeFingerSwipe()
            Mode.SwitchWindow -> switchWindow(centroidX() - originX)
            Mode.FourFinger -> fourFingerSwipe()
            Mode.Done -> emptyList()
        }
    }

    private fun threeFingerSwipe(): List<Message> {
        val dx = centroidX() - originX
        val dy = centroidY() - originY
        if (max(abs(dx), abs(dy)) < swipeStepPx) return emptyList()
        tapCancelled = true
        if (abs(dy) > abs(dx)) {
            mode = Mode.Done
            return if (dy < 0) chord(VK_LWIN, VK_TAB) else chord(VK_LWIN, VK_D)
        }
        mode = Mode.SwitchWindow
        windowSteps = 0
        return listOf(KeyDown(VK_MENU)) + switchWindow(dx)
    }

    /** Steps the Alt+Tab selection so it sits one window further for every [swipeStepPx] the fingers travelled. */
    private fun switchWindow(dx: Float): List<Message> {
        val target = (dx / swipeStepPx).toInt()
        val messages = mutableListOf<Message>()
        while (windowSteps < target) { messages += chord(VK_TAB); windowSteps++ }
        while (windowSteps > target) { messages += chord(VK_SHIFT, VK_TAB); windowSteps-- }
        return messages
    }

    private fun fourFingerSwipe(): List<Message> {
        val dx = centroidX() - originX
        val dy = centroidY() - originY
        if (max(abs(dx), abs(dy)) < swipeStepPx) return emptyList()
        tapCancelled = true
        mode = Mode.Done
        if (abs(dy) > abs(dx)) return emptyList()
        return chord(VK_CONTROL, VK_LWIN, if (dx < 0) VK_RIGHT else VK_LEFT)
    }

    /** Presses [keys] in order and releases them in reverse, like a key combination typed by hand. */
    private fun chord(vararg keys: Int): List<Message> = keys.map { KeyDown(it) } + keys.reversed().map { KeyUp(it) }

    private fun centroidX() = fingers.values.sumOf { it.x.toDouble() }.toFloat() / fingers.size
    private fun centroidY() = fingers.values.sumOf { it.y.toDouble() }.toFloat() / fingers.size

    private fun distance(): Float {
        val (a, b) = fingers.values.toList()
        return hypot(a.x - b.x, a.y - b.y)
    }

    private fun zoom(): List<Message> {
        val notches = ((distance() - startDistance) / zoomStepPx).toInt()
        val delta = (notches - zoomNotchesSent) * WHEEL_NOTCH
        zoomNotchesSent = notches
        return if (delta == 0) emptyList() else listOf(Zoom(delta))
    }

    private fun scroll(): List<Message> {
        val x = centroidX()
        val y = centroidY()
        // Natural: fingers moving left reveal content to the right; fingers moving down reveal content above.
        val direction = if (naturalScroll) 1 else -1
        remainderX -= (x - lastCentroidX) * scrollUnitsPerPx * direction
        remainderY += (y - lastCentroidY) * scrollUnitsPerPx * direction
        lastCentroidX = x; lastCentroidY = y
        val dx = remainderX.toInt()
        val dy = remainderY.toInt()
        if (dx == 0 && dy == 0) return emptyList()
        remainderX -= dx; remainderY -= dy
        return listOf(Scroll(dx, dy))
    }

    /** [speed] is the finger's speed in pixels per millisecond. */
    private fun moveCursor(dx: Float, dy: Float, speed: Float): List<Message> {
        val boost = ((speed - SLOW_SPEED) / (FAST_SPEED - SLOW_SPEED)).coerceIn(0f, 1f)
        val gain = sensitivity * (1 + acceleration * boost)
        remainderX += dx * gain
        remainderY += dy * gain
        val x = remainderX.toInt()
        val y = remainderY.toInt()
        if (x == 0 && y == 0) return emptyList()
        remainderX -= x; remainderY -= y
        return listOf(RelativeMove(x, y))
    }

    private fun up(event: TouchEvent): List<Message> {
        fingers.remove(event.pointerId)
        val endSwitch = if (mode == Mode.SwitchWindow) listOf(KeyUp(VK_MENU)) else emptyList()
        if (fingers.isNotEmpty()) {
            mode = Mode.Done
            return endSwitch
        }
        val isTap = !tapCancelled && event.timeMillis - contactStart <= tapTimeoutMillis
        val wasMode = mode
        mode = Mode.Cursor
        if (wasMode == Mode.Drag) return listOf(ButtonUp(MouseButton.Left))
        if (wasMode == Mode.TapAgain) {
            onFeel()
            tappedAt = event.timeMillis
            return sendWaitingClick() + click(MouseButton.Left)
        }
        if (!isTap || maxFingers > 3) return endSwitch
        onFeel()
        return when (maxFingers) {
            3 -> click(MouseButton.Middle)
            2 -> click(MouseButton.Right)
            else -> {
                tappedAt = event.timeMillis
                if (!tapDrag) return click(MouseButton.Left)
                clickWaiting = true
                deadline = event.timeMillis + tapDragMillis
                emptyList()
            }
        }
    }

    private fun click(button: MouseButton) = listOf(ButtonDown(button), ButtonUp(button))

    private companion object {
        const val WHEEL_NOTCH = 120
        const val DOUBLE_CLICK_MILLIS = 500L

        /** Finger speeds (px/ms) below which acceleration adds nothing, and above which it adds all it can. */
        const val SLOW_SPEED = 0.25f
        const val FAST_SPEED = 1.75f

        /** How long a stretch of a stroke a finger's speed is worked out over. */
        const val SPEED_MILLIS = 8L
        const val VK_TAB = 0x09
        const val VK_SHIFT = 0x10
        const val VK_CONTROL = 0x11
        const val VK_MENU = 0x12
        const val VK_LEFT = 0x25
        const val VK_RIGHT = 0x27
        const val VK_D = 0x44
        const val VK_LWIN = 0x5B
    }
}

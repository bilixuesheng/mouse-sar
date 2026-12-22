package top.xueshg.mousesar.core.cast

import kotlin.math.max
import kotlin.math.min

/**
 * Which part of the 投屏 picture shows on the phone: fitted into the view, zoomed by [scale], with the point
 * ([focusX], [focusY]) of the picture (fractions 0..1) in the middle of the view, as far as the picture reaches: it
 * never leaves a gap at an edge that it could fill. Independent of the view's size, so the same point stays in the
 * middle when a panel takes part of the screen. Pure maths, in view pixels.
 */
data class PictureTransform(val scale: Float = 1f, val focusX: Float = 0.5f, val focusY: Float = 0.5f) {

    /** The picture's rectangle in the view: left, top, width, height. */
    fun pictureRect(viewWidth: Float, viewHeight: Float, pictureWidth: Float, pictureHeight: Float): FloatArray {
        val fit = min(viewWidth / pictureWidth, viewHeight / pictureHeight)
        val width = pictureWidth * fit * scale
        val height = pictureHeight * fit * scale
        return floatArrayOf(start(viewWidth, width, focusX), start(viewHeight, height, focusY), width, height)
    }

    /**
     * The point of the picture under ([x], [y]) in the view, as fractions 0..1 of the picture's width and height;
     * null when the point is outside the picture.
     */
    fun toPicture(x: Float, y: Float, viewWidth: Float, viewHeight: Float, pictureWidth: Float, pictureHeight: Float): Pair<Float, Float>? {
        val rect = pictureRect(viewWidth, viewHeight, pictureWidth, pictureHeight)
        val u = (x - rect[0]) / rect[2]
        val v = (y - rect[1]) / rect[3]
        return if (u in 0f..1f && v in 0f..1f) u to v else null
    }

    /**
     * A pinch and pan: zooms by [zoom] around ([centerX], [centerY]) (so that point stays under the fingers) and moves
     * by ([panX], [panY]). The zoom stays between 1 and [MAX_SCALE].
     */
    fun gesture(
        centerX: Float, centerY: Float, zoom: Float, panX: Float, panY: Float,
        viewWidth: Float, viewHeight: Float, pictureWidth: Float, pictureHeight: Float,
    ): PictureTransform {
        val before = pictureRect(viewWidth, viewHeight, pictureWidth, pictureHeight)
        val newScale = (scale * zoom).coerceIn(1f, MAX_SCALE)
        val applied = newScale / scale
        val width = before[2] * applied
        val height = before[3] * applied
        val left = centerX + panX - (centerX - before[0]) * applied
        val top = centerY + panY - (centerY - before[1]) * applied
        val moved = PictureTransform(newScale, (viewWidth / 2 - left) / width, (viewHeight / 2 - top) / height)
        // What is in the middle now: a gesture back must not first have to undo a pan past the edge.
        val rect = moved.pictureRect(viewWidth, viewHeight, pictureWidth, pictureHeight)
        return moved.copy(focusX = (viewWidth / 2 - rect[0]) / width, focusY = (viewHeight / 2 - rect[1]) / height)
    }

    private fun start(view: Float, picture: Float, focus: Float) =
        if (picture <= view) (view - picture) / 2 else (view / 2 - focus * picture).coerceIn(view - picture, 0f)

    companion object {
        const val MAX_SCALE = 5f

        /** The scale at which the picture covers the whole view, however different their shapes. */
        fun coverScale(viewWidth: Float, viewHeight: Float, pictureWidth: Float, pictureHeight: Float): Float {
            val x = viewWidth / pictureWidth
            val y = viewHeight / pictureHeight
            return max(x, y) / min(x, y)
        }
    }
}

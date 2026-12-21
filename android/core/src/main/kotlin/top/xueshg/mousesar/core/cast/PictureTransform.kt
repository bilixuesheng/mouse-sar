package top.xueshg.mousesar.core.cast

import kotlin.math.max
import kotlin.math.min

/**
 * Where the 投屏 picture sits on the phone: fitted (letterboxed) into the view, then zoomed by [scale] around the
 * view's centre and moved by [offsetX], [offsetY] (view pixels). Pure maths: the screen applies it, and 触屏输入
 * uses [toPicture] to find which point of the 电脑端 display a finger is on.
 */
data class PictureTransform(val scale: Float = 1f, val offsetX: Float = 0f, val offsetY: Float = 0f) {

    /** The picture's rectangle in the view, after fitting, zooming and moving: left, top, width, height. */
    fun pictureRect(viewWidth: Float, viewHeight: Float, pictureWidth: Float, pictureHeight: Float): FloatArray {
        val fit = min(viewWidth / pictureWidth, viewHeight / pictureHeight)
        val width = pictureWidth * fit * scale
        val height = pictureHeight * fit * scale
        return floatArrayOf((viewWidth - width) / 2 + offsetX, (viewHeight - height) / 2 + offsetY, width, height)
    }

    /**
     * The point of the picture under ([x], [y]) in the view, as fractions 0..1 of the picture's width and height;
     * null when the point is outside the picture.
     */
    fun toPicture(x: Float, y: Float, viewWidth: Float, viewHeight: Float, pictureWidth: Float, pictureHeight: Float): Pair<Float, Float>? {
        val (left, top, width, height) = pictureRect(viewWidth, viewHeight, pictureWidth, pictureHeight).let {
            listOf(it[0], it[1], it[2], it[3])
        }
        val u = (x - left) / width
        val v = (y - top) / height
        return if (u in 0f..1f && v in 0f..1f) u to v else null
    }

    /**
     * A pinch and pan: zooms by [zoom] around ([focusX], [focusY]) (so that point stays under the fingers), moves by
     * ([panX], [panY]), then keeps the zoom between 1 and [MAX_SCALE] and the picture covering as much of the view as
     * it can (no drifting off into empty space).
     */
    fun gesture(
        focusX: Float, focusY: Float, zoom: Float, panX: Float, panY: Float,
        viewWidth: Float, viewHeight: Float, pictureWidth: Float, pictureHeight: Float,
    ): PictureTransform {
        val newScale = (scale * zoom).coerceIn(1f, MAX_SCALE)
        val applied = newScale / scale
        // Keep the focus point fixed: offsets are measured from the view centre.
        val cx = viewWidth / 2
        val cy = viewHeight / 2
        val ox = (offsetX - (focusX - cx)) * applied + (focusX - cx) + panX
        val oy = (offsetY - (focusY - cy)) * applied + (focusY - cy) + panY
        return PictureTransform(newScale, ox, oy).clamped(viewWidth, viewHeight, pictureWidth, pictureHeight)
    }

    private fun clamped(viewWidth: Float, viewHeight: Float, pictureWidth: Float, pictureHeight: Float): PictureTransform {
        val rect = pictureRect(viewWidth, viewHeight, pictureWidth, pictureHeight)
        val maxX = max(0f, (rect[2] - viewWidth) / 2)
        val maxY = max(0f, (rect[3] - viewHeight) / 2)
        return copy(offsetX = offsetX.coerceIn(-maxX, maxX), offsetY = offsetY.coerceIn(-maxY, maxY))
    }

    companion object {
        const val MAX_SCALE = 5f
    }
}

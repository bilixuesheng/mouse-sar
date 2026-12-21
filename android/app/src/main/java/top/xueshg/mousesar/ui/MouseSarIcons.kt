package top.xueshg.mousesar.ui

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.PathBuilder
import androidx.compose.ui.graphics.vector.path
import androidx.compose.ui.unit.dp

/** Mouse SAR's own line icons (24 dp, 1.8 dp strokes, round ends), tinted by whoever draws them. */
object MouseSarIcons {
    val Home = icon { moveTo(4f, 10.5f); lineTo(12f, 4f); lineTo(20f, 10.5f); moveTo(6.5f, 9f); lineTo(6.5f, 19f); lineTo(17.5f, 19f); lineTo(17.5f, 9f); moveTo(10f, 19f); lineTo(10f, 14f); lineTo(14f, 14f); lineTo(14f, 19f) }
    val Touchpad = icon { roundRect(3.5f, 4f, 17f, 16f, 3f); moveTo(3.5f, 14.5f); lineTo(20.5f, 14.5f); moveTo(12f, 14.5f); lineTo(12f, 20f) }
    val Keyboard = icon {
        roundRect(2.5f, 6f, 19f, 12f, 2.5f)
        for (x in listOf(6f, 9.33f, 12.66f, 16f)) { moveTo(x, 9.5f); lineTo(x + 0.01f, 9.5f) }
        for (x in listOf(7.5f, 10.8f, 14.1f, 17.4f)) { moveTo(x, 12.5f); lineTo(x + 0.01f, 12.5f) }
        moveTo(8f, 15.5f); lineTo(16f, 15.5f)
    }
    val Cast = icon { roundRect(3f, 4.5f, 18f, 12f, 2.5f); moveTo(9f, 20f); lineTo(15f, 20f); moveTo(12f, 16.5f); lineTo(12f, 20f) }
    val Settings = icon {
        moveTo(4f, 7f); lineTo(20f, 7f); moveTo(4f, 12f); lineTo(20f, 12f); moveTo(4f, 17f); lineTo(20f, 17f)
        circle(9f, 7f, 2.2f); circle(15f, 12f, 2.2f); circle(8f, 17f, 2.2f)
    }
    val Scan = icon {
        moveTo(4f, 9f); lineTo(4f, 5.5f); quadTo(4f, 4f, 5.5f, 4f); lineTo(9f, 4f)
        moveTo(15f, 4f); lineTo(18.5f, 4f); quadTo(20f, 4f, 20f, 5.5f); lineTo(20f, 9f)
        moveTo(20f, 15f); lineTo(20f, 18.5f); quadTo(20f, 20f, 18.5f, 20f); lineTo(15f, 20f)
        moveTo(9f, 20f); lineTo(5.5f, 20f); quadTo(4f, 20f, 4f, 18.5f); lineTo(4f, 15f)
        moveTo(7.5f, 12f); lineTo(16.5f, 12f)
    }
    val Dialpad = icon {
        for (y in listOf(5f, 10f, 15f)) for (x in listOf(7f, 12f, 17f)) circle(x, y, 1.1f)
        circle(12f, 20f, 1.1f)
    }
    val Message = icon { moveTo(5f, 5f); lineTo(19f, 5f); quadTo(20.5f, 5f, 20.5f, 6.5f); lineTo(20.5f, 15f); quadTo(20.5f, 16.5f, 19f, 16.5f); lineTo(10f, 16.5f); lineTo(6f, 20f); lineTo(6f, 16.5f); lineTo(5f, 16.5f); quadTo(3.5f, 16.5f, 3.5f, 15f); lineTo(3.5f, 6.5f); quadTo(3.5f, 5f, 5f, 5f); close() }
    val Floating = icon { roundRect(3.5f, 3.5f, 13f, 10f, 2f); roundRect(9f, 10f, 11.5f, 10f, 2f) }
    val Power = icon { moveTo(12f, 3.5f); lineTo(12f, 11f); moveTo(7f, 6.5f); quadTo(4f, 9f, 4.5f, 13f); quadTo(5.5f, 20f, 12f, 20.5f); quadTo(18.5f, 20f, 19.5f, 13f); quadTo(20f, 9f, 17f, 6.5f) }
    val Pc = Cast
    /** 透明度: a drop of water, half full. */
    val Opacity = icon { moveTo(12f, 3.5f); quadTo(5.5f, 10.5f, 5.5f, 14f); quadTo(5.5f, 20.5f, 12f, 20.5f); quadTo(18.5f, 20.5f, 18.5f, 14f); quadTo(18.5f, 10.5f, 12f, 3.5f); close(); moveTo(6.5f, 14f); lineTo(17.5f, 14f) }
    val Minimize = icon { moveTo(6f, 12f); lineTo(18f, 12f) }
    val Close = icon { moveTo(6.5f, 6.5f); lineTo(17.5f, 17.5f); moveTo(17.5f, 6.5f); lineTo(6.5f, 17.5f) }
    val Phone = icon { roundRect(6.5f, 2.5f, 11f, 19f, 2.5f); moveTo(10.5f, 18f); lineTo(13.5f, 18f) }

    /** The 独立光标 dart, filled. */
    val Cursor = ImageVector.Builder("cursor", 24.dp, 24.dp, 24f, 24f).apply {
        path(fill = SolidColor(Color.Black)) {
            moveTo(3.72f, 7.53f); quadTo(1.40f, 1.14f, 7.86f, 3.81f); lineTo(16.94f, 7.57f); quadTo(23.77f, 10.40f, 18.79f, 12.23f); lineTo(14.75f, 13.72f); quadTo(13.81f, 14.07f, 13.36f, 15.12f); lineTo(11.72f, 18.93f); quadTo(9.62f, 23.78f, 7.20f, 17.11f); close()
        }
    }.build()

    private fun icon(block: PathBuilder.() -> Unit): ImageVector =
        ImageVector.Builder("icon", 24.dp, 24.dp, 24f, 24f).apply {
            path(
                stroke = SolidColor(Color.Black),
                strokeLineWidth = 1.8f,
                strokeLineCap = StrokeCap.Round,
                strokeLineJoin = StrokeJoin.Round,
                pathBuilder = block,
            )
        }.build()

    private fun PathBuilder.roundRect(x: Float, y: Float, w: Float, h: Float, r: Float) {
        moveTo(x + r, y); lineTo(x + w - r, y); quadTo(x + w, y, x + w, y + r); lineTo(x + w, y + h - r)
        quadTo(x + w, y + h, x + w - r, y + h); lineTo(x + r, y + h); quadTo(x, y + h, x, y + h - r)
        lineTo(x, y + r); quadTo(x, y, x + r, y); close()
    }

    private fun PathBuilder.circle(cx: Float, cy: Float, r: Float) {
        moveTo(cx - r, cy); arcTo(r, r, 0f, false, true, cx + r, cy); arcTo(r, r, 0f, false, true, cx - r, cy); close()
    }
}

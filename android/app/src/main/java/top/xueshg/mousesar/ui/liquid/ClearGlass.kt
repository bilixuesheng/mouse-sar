package top.xueshg.mousesar.ui.liquid

import android.graphics.BlurMaskFilter
import android.graphics.Paint
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.neverEqualPolicy
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.GraphicsLayerScope
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.layout.onGloballyPositioned
import com.kyant.backdrop.Backdrop
import com.kyant.backdrop.highlight.Highlight
import com.kyant.backdrop.shadow.Shadow
import kotlin.math.ceil

/**
 * A capsule of glass without blur and refraction, for Android 9 to 11: what the library's drawBackdrop comes to there,
 * with the same shadow, rim and swelling, minus two faults of its own that show on Android 9. It draws the glass into a
 * layer the system keeps, which goes on showing what was scrolled away; and its rim, a blurred outline, came out as
 * lines across the bar.
 */
@Composable
internal fun Modifier.clearGlass(
    backdrop: Backdrop,
    highlight: () -> Highlight,
    shadow: () -> Shadow,
    layerBlock: (GraphicsLayerScope.() -> Unit)?,
    onDrawSurface: DrawScope.() -> Unit,
): Modifier {
    var place by remember { mutableStateOf<LayoutCoordinates?>(null, neverEqualPolicy()) }
    val shadowPaint = remember { Paint(Paint.ANTI_ALIAS_FLAG) }
    return this
        .then(if (layerBlock != null) Modifier.graphicsLayer(layerBlock) else Modifier)
        .drawWithContent {
            drawShadow(shadow(), shadowPaint)
            drawContent()
            drawRim(highlight())
        }
        .clip(CircleShape)
        .onGloballyPositioned { place = it }
        .drawBehind {
            with(backdrop) { drawBackdrop(this@drawBehind, place, layerBlock) }
            onDrawSurface()
        }
}

/** The whole of it, also under the glass: what the glass shows is opaque and covers it. */
private fun DrawScope.drawShadow(shadow: Shadow, paint: Paint) {
    if (shadow.alpha <= 0f) return
    paint.color = shadow.color.copy(alpha = shadow.color.alpha * shadow.alpha).toArgb()
    paint.maskFilter = BlurMaskFilter(shadow.radius.toPx(), BlurMaskFilter.Blur.NORMAL)
    val x = shadow.offset.x.toPx()
    val y = shadow.offset.y.toPx()
    val radius = size.minDimension / 2f
    drawIntoCanvas { it.nativeCanvas.drawRoundRect(x, y, x + size.width, y + size.height, radius, radius, paint) }
}

private fun DrawScope.drawRim(highlight: Highlight) {
    if (highlight.alpha <= 0f) return
    val width = ceil(highlight.width.toPx())
    drawRoundRect(
        highlight.style.color,
        topLeft = Offset(width / 2f, width / 2f),
        size = Size(size.width - width, size.height - width),
        cornerRadius = CornerRadius((size.minDimension - width) / 2f),
        style = Stroke(width),
        alpha = highlight.alpha,
        blendMode = highlight.style.blendMode,
    )
}

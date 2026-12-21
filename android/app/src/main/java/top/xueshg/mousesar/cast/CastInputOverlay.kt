package top.xueshg.mousesar.cast

import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.runtime.Composable
import androidx.compose.ui.unit.IntSize
import top.xueshg.mousesar.core.cast.PictureTransform
import top.xueshg.mousesar.core.protocol.CastStarted

/** 触屏输入 and 键盘输入 over the 投屏 picture. */
@Composable
internal fun CastInputOverlay(
    input: CastInput,
    transform: PictureTransform,
    viewSize: IntSize,
    videoSize: IntSize?,
    started: CastStarted?,
    contentPadding: PaddingValues,
) {
    // Filled in by the 触屏输入 and 键盘输入 tickets.
}

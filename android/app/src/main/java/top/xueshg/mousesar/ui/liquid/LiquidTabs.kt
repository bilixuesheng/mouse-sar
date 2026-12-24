// SPDX-License-Identifier: Apache-2.0
// Based on AndroidLiquidGlass 2.0.0 by Kyant0 (https://github.com/Kyant0/AndroidLiquidGlass), as adapted in
// Ghost Downloader's Android app (Apache-2.0 files) — modified for Mouse SAR: the bar can also stand upright, and can
// draw itself without the glass, with the same gestures and motion; and the glass adds no colours of its own.
// Original: catalog/components/LiquidBottomTabs.kt, LiquidBottomTab.kt
package top.xueshg.mousesar.ui.liquid

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.EaseOut
import androidx.compose.animation.core.spring
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.RoundRect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.GraphicsLayerScope
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.compositeOver
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.util.fastCoerceIn
import androidx.compose.ui.util.fastRoundToInt
import androidx.compose.ui.util.lerp
import com.kyant.backdrop.Backdrop
import com.kyant.backdrop.BackdropEffectScope
import com.kyant.backdrop.backdrops.layerBackdrop
import com.kyant.backdrop.backdrops.rememberCombinedBackdrop
import com.kyant.backdrop.backdrops.rememberLayerBackdrop
import com.kyant.backdrop.drawBackdrop
import com.kyant.backdrop.effects.blur
import com.kyant.backdrop.effects.colorControls
import com.kyant.backdrop.effects.lens
import com.kyant.backdrop.highlight.Highlight
import com.kyant.backdrop.shadow.InnerShadow
import com.kyant.backdrop.shadow.Shadow
import kotlin.math.abs
import kotlin.math.sign
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch
import top.xueshg.mousesar.shell.BarGlass
import androidx.compose.ui.graphics.lerp as lerpColor

/** How much the content of a tab is enlarged right now: the copy inside the bubble swells with it. */
private val LocalLiquidTabScale = staticCompositionLocalOf { { 1f } }

/** How much of the accent colour a tab has right now, 0 to 1. */
internal val LocalLiquidTabAccent = staticCompositionLocalOf<(index: Int) -> Float> { { 0f } }

/**
 * The accent colour is for the tab in the middle of the bubble: none is left from half a tab away on. What the edge of the
 * bubble refracts belongs to another tab, and keeps the colour that one has beside the bubble.
 */
internal fun accentShare(bubbleAt: Float, index: Int): Float = (1f - 2f * abs(bubbleAt - index)).coerceIn(0f, 1f)

/** The bar's height lying down, or its width standing [vertical]; both grow with the user's text size. */
@Composable
internal fun liquidBarThickness(vertical: Boolean): Dp = with(LocalDensity.current) {
    val label = MaterialTheme.typography.labelSmall
    // Upright, three characters have to fit across the bubble.
    maxOf(64.dp, if (vertical) label.fontSize.toDp() * 3 + 26.dp else 48.dp + label.lineHeight.toDp())
}

/**
 * The tab bar: a capsule with the selected tab in a bubble, which swells while pressed and can be dragged along the
 * bar. It fills [modifier]'s length, sideways or, with [vertical], top to bottom. The page in [backdrop] shows through
 * the [glass]; without any it is plain colours, moving exactly the same. [content] draws one tab.
 */
@Composable
internal fun LiquidTabs(
    selectedTabIndex: () -> Int,
    onTabSelected: (index: Int) -> Unit,
    backdrop: Backdrop,
    glass: BarGlass,
    tabLabels: List<String>,
    vertical: Boolean,
    modifier: Modifier = Modifier,
    content: @Composable ColumnScope.(index: Int) -> Unit,
) {
    val tabsCount = tabLabels.size
    val colors = MaterialTheme.colorScheme
    val isLightTheme = colors.surface.luminance() > 0.5f
    val containerColor = (if (isLightTheme) Color.White else Color.Black).copy(alpha = 0.55f)
    val plainBar = colors.surfaceContainerHigh
    val plainBubble = colors.onSurface.copy(alpha = 0.08f).compositeOver(plainBar)
    val plainBubblePressed = colors.surface
    val plainEdge = colors.outlineVariant.copy(alpha = 0.45f)

    val l = ((if (isLightTheme) 0.58f else 0.42f) * 2f - 1f).let { sign(it) * it * it }
    val glassBrightness = if (l > 0f) lerp(0.1f, 0.5f, l) else lerp(0.1f, -0.2f, -l)
    // Not more saturated, as in the original: what the glass refracts keeps its own colours.
    val glassContrast = if (l > 0f) lerp(1f, 0f, l) else 1f

    val tabsBackdrop = rememberLayerBackdrop()

    BoxWithConstraints(
        modifier,
        contentAlignment = if (vertical) Alignment.TopCenter else Alignment.CenterStart,
    ) {
        val density = LocalDensity.current
        val thickness = liquidBarThickness(vertical)
        val length = if (vertical) constraints.maxHeight else constraints.maxWidth
        val tabLength = with(density) { (length.toFloat() - 8f.dp.toPx()) / tabsCount }
        // Tabs run left to right, or right to left in such languages; upright always from the top.
        val forward = vertical || LocalLayoutDirection.current == LayoutDirection.Ltr
        val direction = if (forward) 1f else -1f

        val offsetAnimation = remember { Animatable(0f) }
        val panelOffset by remember(density, length) {
            derivedStateOf {
                val fraction = (offsetAnimation.value / length).fastCoerceIn(-1f, 1f)
                with(density) {
                    4f.dp.toPx() * fraction.sign * EaseOut.transform(abs(fraction))
                }
            }
        }

        val animationScope = rememberCoroutineScope()
        val currentSelectedTabIndex by rememberUpdatedState(selectedTabIndex)
        val currentOnTabSelected by rememberUpdatedState(onTabSelected)
        val drag = remember(animationScope, tabLength, forward, vertical) {
            LiquidDrag(
                animationScope = animationScope,
                // withoutReadObservation: 玻璃绘制层不订阅 Tab 状态，由下方 snapshotFlow 驱动。
                initialValue = Snapshot.withoutReadObservation {
                    currentSelectedTabIndex().toFloat()
                },
                valueRange = 0f..(tabsCount - 1).toFloat(),
                visibilityThreshold = 0.001f,
                initialScale = 1f,
                pressedScale = 78f / 56f,
                onDragStarted = {},
                onDragCancelled = {
                    updateTarget(currentSelectedTabIndex().toFloat())
                    animationScope.launch { offsetAnimation.animateTo(0f, spring(1f, 300f, 0.5f)) }
                },
                onDragStopped = {
                    val targetIndex = targetValue.fastRoundToInt().fastCoerceIn(0, tabsCount - 1)
                    updateTarget(targetIndex.toFloat())
                    currentOnTabSelected(targetIndex)
                    animationScope.launch {
                        offsetAnimation.animateTo(
                            0f,
                            spring(1f, 300f, 0.5f),
                        )
                    }
                },
                onDrag = { _, dragAmount ->
                    val along = if (vertical) dragAmount.y else dragAmount.x
                    updateValue(
                        (targetValue + along / tabLength * direction)
                            .fastCoerceIn(0f, (tabsCount - 1).toFloat()),
                    )
                    animationScope.launch {
                        offsetAnimation.snapTo(offsetAnimation.value + along)
                    }
                },
            )
        }
        // 单向驱动：主壳状态 → 气泡，不回写，避免快速切换时索引互相覆盖。
        LaunchedEffect(drag) {
            snapshotFlow { currentSelectedTabIndex() }
                .collectLatest { index ->
                    drag.updateTarget(
                        index.fastCoerceIn(0, tabsCount - 1).toFloat(),
                    )
                }
        }

        /** The middle of the bubble within an area of this [size] that spans the bar's length. */
        fun bubbleCentre(size: Size): Offset {
            val inset = with(density) { 4f.dp.toPx() } + (drag.value + 0.5f) * tabLength
            return when {
                vertical -> Offset(size.width / 2f, inset + panelOffset)
                forward -> Offset(inset + panelOffset, size.height / 2f)
                else -> Offset(size.width - inset + panelOffset, size.height / 2f)
            }
        }

        /** How much the bubble is enlarged, along the bar and across: more while pressed, stretched by its speed. */
        fun bubbleScale(): Pair<Float, Float> {
            val velocity = drag.velocity / 10f
            return drag.scaleX / (1f - (velocity * 0.75f).fastCoerceIn(-0.2f, 0.2f)) to
                drag.scaleY * (1f - (velocity * 0.25f).fastCoerceIn(-0.2f, 0.2f))
        }

        val moveAlong: GraphicsLayerScope.(Float) -> Unit = { by -> if (vertical) translationY = by else translationX = by }
        val scaleBar: GraphicsLayerScope.() -> Unit = {
            val scale = lerp(1f, 1f + 16f.dp.toPx() / size.maxDimension, drag.pressProgress)
            scaleX = scale
            scaleY = scale
        }
        val scaleBubble: GraphicsLayerScope.() -> Unit = {
            val (along, across) = bubbleScale()
            scaleX = if (vertical) across else along
            scaleY = if (vertical) along else across
        }
        fun Modifier.spanBar(thickness: Dp) = if (vertical) width(thickness).fillMaxHeight() else height(thickness).fillMaxWidth()
        fun Modifier.barEnds(padding: Dp) = if (vertical) padding(vertical = padding) else padding(horizontal = padding)

        val highlight = remember(drag) {
            LiquidHighlight(animationScope = animationScope, position = { size, _ -> bubbleCentre(size) })
        }

        TabContents(
            tabsCount, vertical,
            Modifier
                .clearAndSetSemantics {}
                .graphicsLayer { moveAlong(panelOffset) }
                .then(
                    if (glass == BarGlass.None) {
                        Modifier
                            .graphicsLayer(scaleBar)
                            .background(plainBar.copy(alpha = 0.96f), CircleShape)
                            .border(0.6.dp, plainEdge, CircleShape)
                    } else {
                        Modifier
                            .glass(
                                glass, backdrop,
                                effects = {
                                    colorControls(
                                        brightness = glassBrightness,
                                        contrast = glassContrast,
                                    )
                                    blur(6.dp.toPx())
                                    lens(
                                        6.dp.toPx(),
                                        size.minDimension * 0.75f,
                                        depthEffect = true,
                                    )
                                },
                                highlight = { Highlight.Plain },
                                layerBlock = scaleBar,
                                onDrawSurface = { drawRect(containerColor) },
                            )
                            .then(highlight.modifier)
                    },
                )
                .spanBar(thickness)
                .padding(4f.dp),
            content,
        )

        val bubbleModifier = Modifier
            .barEnds(4f.dp)
            .graphicsLayer { moveAlong(drag.value * tabLength * direction + panelOffset) }
        val bubbleSize = if (vertical) {
            Modifier.width(thickness - 8.dp).fillMaxHeight(1f / tabsCount)
        } else {
            Modifier.height(thickness - 8.dp).fillMaxWidth(1f / tabsCount)
        }

        CompositionLocalProvider(
            LocalLiquidTabScale provides { lerp(1f, 1.2f, drag.pressProgress) },
            LocalLiquidTabAccent provides { index -> accentShare(drag.value, index) },
        ) {
            if (glass == BarGlass.None) {
                // The bubble covers the tabs under it; the accent coloured copy on top shows only inside it.
                Box(
                    bubbleModifier
                        .graphicsLayer {
                            scaleBubble()
                            shape = CircleShape
                            shadowElevation = 5.dp.toPx() * drag.pressProgress
                        }
                        .drawBehind {
                            val color = lerpColor(plainBubble, plainBubblePressed, drag.pressProgress)
                            drawRoundRect(color, cornerRadius = CornerRadius(size.minDimension / 2f))
                        }
                        .then(bubbleSize),
                )
                val bubble = remember { Path() }
                TabContents(
                    tabsCount, vertical,
                    Modifier
                        .clearAndSetSemantics {}
                        .drawWithContent {
                            val (along, across) = bubbleScale()
                            val halfAlong = tabLength / 2f * along
                            val halfAcross = (if (vertical) size.width else size.height) / 2f * across
                            val half = if (vertical) Offset(halfAcross, halfAlong) else Offset(halfAlong, halfAcross)
                            val centre = bubbleCentre(size)
                            bubble.rewind()
                            bubble.addRoundRect(RoundRect(Rect(centre - half, centre + half), CornerRadius(minOf(half.x, half.y))))
                            clipPath(bubble) { this@drawWithContent.drawContent() }
                        }
                        .graphicsLayer { moveAlong(panelOffset) }
                        .spanBar(thickness - 8.dp)
                        .barEnds(4f.dp),
                    content,
                )
            } else {
                // 强调色克隆层：alpha(0f) 不可见，录制进 tabsBackdrop，透过选中气泡透出。
                TabContents(
                    tabsCount, vertical,
                    Modifier
                        .clearAndSetSemantics {}
                        .alpha(0f)
                        .layerBackdrop(tabsBackdrop)
                        .graphicsLayer { moveAlong(panelOffset) }
                        .glass(
                            glass, backdrop,
                            effects = {
                                val progress = drag.pressProgress
                                colorControls(
                                    brightness = glassBrightness,
                                    contrast = glassContrast,
                                )
                                blur(6.dp.toPx())
                                lens(
                                    6.dp.toPx() * progress,
                                    size.minDimension * 0.75f * progress,
                                    depthEffect = true,
                                )
                            },
                            highlight = {
                                val progress = drag.pressProgress
                                Highlight.Default.copy(alpha = progress)
                            },
                            onDrawSurface = { drawRect(containerColor) },
                        )
                        .then(highlight.modifier)
                        .spanBar(thickness - 8.dp)
                        .barEnds(4f.dp),
                    content,
                )
                Box(
                    bubbleModifier
                        .glass(
                            glass, rememberCombinedBackdrop(backdrop, tabsBackdrop),
                            effects = {
                                val progress = drag.pressProgress
                                // Refraction only: with chromaticAberration it splits into a rainbow around the bubble.
                                lens(10f.dp.toPx() * progress, 14f.dp.toPx() * progress)
                            },
                            highlight = {
                                val progress = drag.pressProgress
                                Highlight.Default.copy(alpha = progress)
                            },
                            shadow = {
                                val progress = drag.pressProgress
                                Shadow(alpha = progress)
                            },
                            innerShadow = {
                                val progress = drag.pressProgress
                                InnerShadow(
                                    radius = 8f.dp * progress,
                                    alpha = progress,
                                )
                            },
                            layerBlock = scaleBubble,
                            onDrawSurface = {
                                val progress = drag.pressProgress
                                drawRect(
                                    if (isLightTheme) Color.Black.copy(0.1f)
                                    else Color.White.copy(0.1f),
                                    alpha = 1f - progress,
                                )
                                drawRect(Color.Black.copy(alpha = 0.03f * progress))
                            },
                        )
                        .then(bubbleSize),
                )
            }
        }

        // Stable hit targets stay above the transformed lens; only the selected target handles dragging.
        val selectedIndex = currentSelectedTabIndex()
        AlongBar(tabsCount, vertical, Modifier.spanBar(thickness).padding(4.dp).selectableGroup()) { index, tabModifier ->
            val isSelected = index == selectedIndex
            Box(
                tabModifier
                    .selectable(
                        selected = isSelected,
                        interactionSource = null,
                        indication = null,
                        role = Role.Tab,
                        onClick = { currentOnTabSelected(index) },
                    )
                    .semantics { contentDescription = tabLabels[index] }
                    .then(if (isSelected) highlight.gestureModifier.then(drag.modifier) else Modifier),
            )
        }
    }
}

@Composable
private fun Modifier.glass(
    glass: BarGlass,
    backdrop: Backdrop,
    effects: BackdropEffectScope.() -> Unit,
    highlight: () -> Highlight,
    shadow: () -> Shadow = { Shadow.Default },
    innerShadow: (() -> InnerShadow)? = null,
    layerBlock: (GraphicsLayerScope.() -> Unit)? = null,
    onDrawSurface: DrawScope.() -> Unit,
): Modifier = if (glass == BarGlass.Clear) {
    // Neither the effects nor the inner shadow exist below Android 12.
    clearGlass(backdrop, highlight, shadow, layerBlock, onDrawSurface)
} else {
    drawBackdrop(backdrop, { CircleShape }, effects, highlight, shadow, innerShadow, layerBlock, onDrawSurface = onDrawSurface)
}

/** Equal parts of the bar, one per tab, side by side or stacked. */
@Composable
private fun AlongBar(count: Int, vertical: Boolean, modifier: Modifier, tab: @Composable (index: Int, modifier: Modifier) -> Unit) {
    if (vertical) {
        Column(modifier) { repeat(count) { tab(it, Modifier.weight(1f).fillMaxWidth()) } }
    } else {
        Row(modifier) { repeat(count) { tab(it, Modifier.weight(1f).fillMaxHeight()) } }
    }
}

@Composable
private fun TabContents(count: Int, vertical: Boolean, modifier: Modifier, content: @Composable ColumnScope.(index: Int) -> Unit) {
    val scale = LocalLiquidTabScale.current
    AlongBar(count, vertical, modifier) { index, tabModifier ->
        Column(
            tabModifier
                .clip(CircleShape)
                .fillMaxSize()
                .graphicsLayer {
                    scaleX = scale()
                    scaleY = scale()
                },
            verticalArrangement = Arrangement.spacedBy(2f.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) { content(index) }
    }
}

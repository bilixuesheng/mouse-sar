package top.xueshg.mousesar.ui

import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.foundation.background
import androidx.compose.foundation.interaction.InteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBars
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ButtonGroupDefaults
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.LinearWavyProgressIndicator
import androidx.compose.material3.ListItem
import androidx.compose.material3.ListItemDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.ToggleButton
import androidx.compose.material3.ToggleButtonDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.semantics.toggleableState
import androidx.compose.ui.state.ToggleableState
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/** Pages do not get wider than this: on a tablet, or sideways, rows would stretch out of sight of each other. */
private val MaxPageWidth = 640.dp

/** Lower screens (a phone held sideways) keep nothing but the title at the top of a page. */
private const val MIN_HEIGHT_TO_PIN = 600

/** A tab page's large title, Material 3 Expressive style. */
@Composable
fun PageTitle(title: String, subtitle: String? = null) {
    Column(Modifier.padding(start = 6.dp, top = 18.dp, bottom = 10.dp).semantics { heading() }) {
        Text(title, style = MaterialTheme.typography.displaySmall, fontWeight = FontWeight.SemiBold)
        if (subtitle != null) {
            Text(subtitle, style = MaterialTheme.typography.bodyLarge, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

/**
 * The frame of a [SubPage]: a back button, title and [actions] that stay at the top, the content scrolling under them.
 * With [scrolling] off the content fills what is left and scrolls by itself, for long lists. [pinned] stays above the
 * content, unless the screen is too low to give away its height: then it scrolls with it.
 */
@Composable
fun SubPageFrame(
    title: String,
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    scrolling: Boolean = true,
    actions: @Composable RowScope.() -> Unit = {},
    pinned: (@Composable () -> Unit)? = null,
    content: @Composable ColumnScope.() -> Unit,
) {
    val colors = MaterialTheme.colorScheme
    val scroll = rememberScrollState()
    val pin = pinned != null && LocalConfiguration.current.screenHeightDp >= MIN_HEIGHT_TO_PIN
    Column(
        modifier.fillMaxSize().background(colors.surface).windowInsetsPadding(WindowInsets.systemBars.union(WindowInsets.displayCutout).union(WindowInsets.ime)),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Row(Modifier.widthIn(max = MaxPageWidth).fillMaxWidth().padding(horizontal = 12.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
            FilledTonalIconButton(
                onClick = onBack,
                colors = IconButtonDefaults.filledTonalIconButtonColors(containerColor = colors.surfaceContainerHigh),
                modifier = Modifier.semantics { contentDescription = "返回" },
                shapes = IconButtonDefaults.shapes(),
            ) { Icon(MouseSarIcons.Back, null) }
            Spacer(Modifier.size(12.dp))
            Text(
                title, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f).semantics { heading() },
            )
            actions()
        }
        if (pin) Box(Modifier.widthIn(max = MaxPageWidth).padding(start = 16.dp, end = 16.dp, top = 6.dp, bottom = 12.dp)) { pinned!!() }
        if (!scrolling) Column(Modifier.weight(1f).widthIn(max = MaxPageWidth).fillMaxWidth(), content = content)
        else Column(
            Modifier.weight(1f).widthIn(max = MaxPageWidth).fillMaxWidth().verticalScroll(scroll).padding(start = 16.dp, end = 16.dp, top = if (pin) 0.dp else 6.dp, bottom = 28.dp),
            verticalArrangement = Arrangement.spacedBy(18.dp),
        ) {
            if (!pin) pinned?.invoke()
            content()
        }
    }
}

/** A rounded section card with an optional heading. */
@Composable
fun SectionCard(
    title: String? = null,
    modifier: Modifier = Modifier,
    color: Color = MaterialTheme.colorScheme.surfaceContainerLow,
    content: @Composable ColumnScope.() -> Unit,
) {
    Surface(modifier.fillMaxWidth(), shape = MaterialTheme.shapes.extraLarge, color = color) {
        Column(Modifier.padding(18.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            if (title != null) {
                Text(title, style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.primary)
            }
            content()
        }
    }
}

/** Setting rows that belong together: one rounded block with thin gaps, a heading above and a [note] below. */
@Composable
fun SettingGroup(title: String? = null, note: String? = null, content: @Composable ColumnScope.() -> Unit) {
    Column(Modifier.fillMaxWidth()) {
        if (title != null) {
            Text(
                title,
                style = MaterialTheme.typography.titleSmall,
                color = MaterialTheme.colorScheme.primary,
                modifier = Modifier.padding(start = 16.dp, end = 16.dp, bottom = 8.dp).semantics { heading() },
            )
        }
        Column(Modifier.fillMaxWidth().clip(MaterialTheme.shapes.largeIncreased), verticalArrangement = Arrangement.spacedBy(2.dp), content = content)
        if (note != null) {
            Text(
                note,
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 8.dp),
            )
        }
    }
}

/**
 * A row of a [SettingGroup]: icon, title and subtitle, and something at the end. One that can be tapped grows round
 * corners while the finger is on it and springs back after. [detail] goes below the subtitle.
 */
@Composable
fun ListRow(
    title: String,
    subtitle: String? = null,
    icon: ImageVector? = null,
    onClick: (() -> Unit)? = null,
    enabled: Boolean = true,
    modifier: Modifier = Modifier,
    titleLines: Int = Int.MAX_VALUE,
    detail: (@Composable () -> Unit)? = null,
    trailing: (@Composable RowScope.() -> Unit)? = null,
) {
    val colors = MaterialTheme.colorScheme
    val view = LocalView.current
    val text = @Composable { Text(title, maxLines = titleLines, overflow = TextOverflow.Ellipsis) }
    val supporting = subtitle?.let {
        @Composable {
            Column {
                Text(it)
                detail?.invoke()
            }
        }
    }
    val leading = icon?.let {
        @Composable {
            Box(Modifier.size(40.dp).background(colors.secondaryContainer, CircleShape), contentAlignment = Alignment.Center) {
                Icon(it, null, Modifier.size(22.dp), tint = colors.onSecondaryContainer)
            }
        }
    }
    // Material puts what it is given here on top of each other.
    val end = trailing?.let { @Composable { Row(verticalAlignment = Alignment.CenterVertically, content = it) } }
    if (onClick == null) {
        ListItem(text, modifier, supportingContent = supporting, leadingContent = leading, trailingContent = end, colors = ListItemDefaults.colors(containerColor = colors.surfaceContainerLow))
    } else {
        ListItem(
            onClick = { view.buzz(); onClick() },
            modifier = modifier,
            enabled = enabled,
            leadingContent = leading,
            trailingContent = end,
            supportingContent = supporting,
            verticalAlignment = Alignment.CenterVertically,
            shapes = ListItemDefaults.shapes(pressedShape = MaterialTheme.shapes.extraLarge),
            colors = ListItemDefaults.segmentedColors(containerColor = colors.surfaceContainerLow),
            content = text,
        )
    }
}

/** A [ListRow] that leads to another page. */
@Composable
fun PageRow(title: String, subtitle: String, icon: ImageVector, modifier: Modifier = Modifier, onClick: () -> Unit) =
    ListRow(title, subtitle, icon, onClick, modifier = modifier) { Icon(MouseSarIcons.Forward, null, Modifier.size(20.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }

/** A [ListRow] with a switch; tapping anywhere on it switches. */
@Composable
fun SwitchRow(title: String, description: String?, checked: Boolean, enabled: Boolean = true, onCheckedChange: (Boolean) -> Unit) {
    ListRow(
        title, description,
        onClick = { onCheckedChange(!checked) },
        enabled = enabled,
        modifier = Modifier.semantics { role = Role.Switch; toggleableState = ToggleableState(checked) },
    ) { Switch(checked = checked, onCheckedChange = null, enabled = enabled) }
}

/** A row with a slider; [text] is the value as shown. */
@Composable
fun SliderRow(title: String, text: String, value: Float, range: ClosedFloatingPointRange<Float>, onChange: (Float) -> Unit) {
    Column(Modifier.fillMaxWidth().background(MaterialTheme.colorScheme.surfaceContainerLow).padding(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 4.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(title, style = MaterialTheme.typography.bodyLarge, modifier = Modifier.weight(1f))
            Text(text, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        Slider(value, onChange, valueRange = range, modifier = Modifier.semantics { contentDescription = title; stateDescription = text })
    }
}

/** A row that picks one of a few [options] (value to label). */
@Composable
fun <T> ChoiceRow(title: String, description: String?, options: List<Pair<T, String>>, selected: T, onSelect: (T) -> Unit) {
    Column(Modifier.fillMaxWidth().background(MaterialTheme.colorScheme.surfaceContainerLow).padding(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 6.dp)) {
        Text(title, style = MaterialTheme.typography.bodyLarge)
        if (description != null) Text(description, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.size(4.dp))
        ChoiceButtons(options, selected, onSelect)
    }
}

/**
 * One of a few [options] (value to label), as buttons joined in one bar: the chosen one is round, and so are the others
 * while pressed. Where they do not fit side by side (large text), they go on below.
 */
@Composable
fun <T> ChoiceButtons(options: List<Pair<T, String>>, selected: T, onSelect: (T) -> Unit) {
    val view = LocalView.current
    val round = ButtonGroupDefaults.connectedButtonCheckedShape
    FlowRow(Modifier.fillMaxWidth().selectableGroup(), horizontalArrangement = Arrangement.spacedBy(ButtonGroupDefaults.ConnectedSpaceBetween)) {
        options.forEachIndexed { index, (value, label) ->
            ToggleButton(
                checked = value == selected,
                onCheckedChange = { view.buzz(); onSelect(value) },
                shapes = when (index) {
                    0 -> ButtonGroupDefaults.connectedLeadingButtonShapes(pressedShape = round)
                    options.lastIndex -> ButtonGroupDefaults.connectedTrailingButtonShapes(pressedShape = round)
                    else -> ButtonGroupDefaults.connectedMiddleButtonShapes(pressedShape = round)
                },
                colors = ToggleButtonDefaults.toggleButtonColors(containerColor = MaterialTheme.colorScheme.surfaceContainerHigh),
                contentPadding = PaddingValues(horizontal = 6.dp, vertical = 8.dp),
                modifier = Modifier.weight(1f).semantics { role = Role.RadioButton },
            ) { Text(label, maxLines = 1) }
        }
    }
}

/**
 * The shape of something of our own that can be pressed: corners of [resting], which spring to [pressed] while the
 * finger is on it, as Material's own buttons do.
 */
@Composable
fun pressedShape(touches: InteractionSource, resting: Dp, pressed: Dp): Shape {
    val held by touches.collectIsPressedAsState()
    val corner by animateDpAsState(if (held) pressed else resting, MaterialTheme.motionScheme.fastSpatialSpec(), label = "corner")
    return RoundedCornerShape(corner.coerceAtLeast(0.dp))
}

@Composable
fun Hint(text: String) {
    Text(text, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
}

/**
 * A download or a file on its way. [part]: how much of it is there, from 0 to 1; null while that is not known. It is told
 * in steps, ten a second at most, and the bar glides from one to the next. A wave runs along it, as in Ghost Downloader.
 */
@Composable
fun ProgressLine(part: Float?, modifier: Modifier = Modifier) {
    if (part == null) {
        LinearWavyProgressIndicator(modifier.fillMaxWidth())
        return
    }
    val shown by animateFloatAsState(part.coerceIn(0f, 1f), spring(Spring.DampingRatioNoBouncy, Spring.StiffnessLow), label = "progress")
    LinearWavyProgressIndicator({ shown }, modifier.fillMaxWidth(), amplitude = { 1f }, stopSize = 0.dp)
}

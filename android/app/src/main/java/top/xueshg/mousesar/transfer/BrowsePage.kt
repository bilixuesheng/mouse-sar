package top.xueshg.mousesar.transfer

import android.net.Uri
import android.text.format.Formatter
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.ripple
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.listSaver
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.SnapshotStateMap
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import java.io.IOException
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.connection.problemOf
import top.xueshg.mousesar.core.protocol.PcEntry
import top.xueshg.mousesar.core.protocol.PcEntryKind
import top.xueshg.mousesar.core.protocol.ProtocolException
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.ui.EmphasizedDecelerate
import top.xueshg.mousesar.ui.ListRow
import top.xueshg.mousesar.ui.MouseSarIcons
import top.xueshg.mousesar.ui.SettingGroup
import top.xueshg.mousesar.ui.SubPageFrame
import top.xueshg.mousesar.ui.pressedShape
import top.xueshg.mousesar.ui.sharedContainer

/** 浏览磁盘: the folders of the connected 电脑端, to take files from and put files into. */
@Composable
fun BrowsePage(onBack: () -> Unit) {
    val context = LocalContext.current
    val state by ConnectionManager.state.collectAsState()
    val connected = when (val now = state) {
        is ConnectionManager.State.Connected -> now.pc
        is ConnectionManager.State.Reconnecting -> now.pc
        else -> null
    }
    // The page still shows for a moment after the connection has gone.
    val kept = remember { arrayOf(connected) }
    if (connected != null) kept[0] = connected
    val pc = kept[0] ?: return
    val transfers by Transfers.list.collectAsState()
    BrowseFolders(
        pc.fingerprint,
        load = { listPcFolder(pc, it) },
        transfers,
        onDownload = { Transfers.download(context, it) },
        onUpload = { uris, folder -> Transfers.sendFiles(context, uris, folder) },
        onBack,
        Modifier.sharedContainer(BROWSE_CONTAINER, page = true),
    )
}

private val TrailSaver = listSaver<List<Crumb>, String>(
    save = { trail -> trail.flatMap { listOf(it.name, it.path) } },
    restore = { it.chunked(2) { (name, path) -> Crumb(name, path) } },
)

/**
 * The folders behind [load] (by path; empty is the drives) of the 电脑端 [key]. Back goes up a folder, and from the
 * drives to the page before. Tapping a file picks it. [known] is what has been loaded: shown at once on coming back to
 * a folder, while it is loaded again.
 */
@Composable
internal fun BrowseFolders(
    key: String,
    load: suspend (String) -> List<PcEntry>,
    transfers: List<Transfer>,
    onDownload: (List<PcFile>) -> Unit,
    onUpload: (List<Uri>, String) -> Unit,
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    known: SnapshotStateMap<String, List<PcEntry>> = remember(key) { mutableStateMapOf() },
    start: List<Crumb> = emptyList(),
) {
    val settings = AppSettings.get(LocalContext.current)
    val order = PcOrder.entries.firstOrNull { it.name == settings.browseOrder } ?: PcOrder.Name
    var trail by rememberSaveable(key, stateSaver = TrailSaver) { mutableStateOf(start) }
    val path = trail.lastOrNull()?.path.orEmpty()
    val problems = remember(key) { mutableStateMapOf<String, String>() }
    var picked by remember(key, path) { mutableStateOf(emptySet<String>()) }
    var attempt by remember { mutableIntStateOf(0) }
    val arrived = transfers.count { path.isNotEmpty() && it.place == path && !it.incoming && it.state == TransferState.Done }
    LaunchedEffect(key, path, arrived, attempt) {
        problems.remove(path)
        try {
            known[path] = load(path)
        } catch (e: IOException) {
            problems[path] = problemOf(e)
        } catch (_: ProtocolException) {
            problems[path] = "和电脑端的版本对不上，请把两边都更新到最新"
        }
    }
    val up = { if (trail.isEmpty()) onBack() else trail = trail.dropLast(1) }
    BackHandler(picked.isNotEmpty() || trail.isNotEmpty()) { if (picked.isNotEmpty()) picked = emptySet() else up() }

    val folders = rememberSaveableStateHolder()
    SubPageFrame(
        trail.lastOrNull()?.name ?: "电脑磁盘", up, modifier, scrolling = false,
        actions = { if (path.isNotEmpty()) OrderMenu(order) { settings.browseOrder = it.name } },
    ) {
        if (trail.isNotEmpty()) Trail(trail) { trail = trail.take(it) }
        AnimatedContent(
            trail, Modifier.weight(1f).fillMaxWidth(),
            transitionSpec = {
                val side = if (targetState.size >= initialState.size) 1 else -1
                fadeIn(tween(250, delayMillis = 40)) + slideInHorizontally(tween(350, easing = EmphasizedDecelerate)) { side * it / 6 } togetherWith fadeOut(tween(100))
            },
            contentKey = { it.lastOrNull()?.path.orEmpty() },
            label = "folder",
        ) { shown ->
            val at = shown.lastOrNull()?.path.orEmpty()
            folders.SaveableStateProvider(at) {
                val entries = known[at]
                val problem = problems[at]
                when {
                    problem != null -> Trouble(problem) { attempt++ }
                    entries == null -> Box(Modifier.fillMaxSize(), Alignment.Center) { CircularProgressIndicator() }
                    at.isEmpty() -> Drives(entries) { trail = trail + Crumb(it.name, it.path) }
                    entries.isEmpty() -> Message("这个文件夹是空的", "隐藏的文件和系统文件不显示")
                    else -> FolderRows(
                        remember(entries, order) { entries.inOrder(order) }, picked,
                        onFolder = { trail = shown + Crumb(it.name, pathOf(at, it)) },
                        onFile = { picked = if (it.name in picked) picked - it.name else picked + it.name },
                    )
                }
            }
        }
        val moving = transfers.count { it.state == TransferState.Waiting || it.state == TransferState.Running }
        if (moving > 0) Moving(moving, onBack)
        val files = known[path].orEmpty().filter { it.kind == PcEntryKind.File }
        val chosen = files.filter { it.name in picked }
        when {
            path.isEmpty() || path in problems -> Unit
            chosen.isEmpty() -> UploadButton { onUpload(it, path) }
            else -> PickedBar(
                chosen, all = chosen.size == files.size,
                onClear = { picked = emptySet() },
                onAll = { picked = files.map { it.name }.toSet() },
                onDownload = {
                    onDownload(chosen.map { PcFile(pathOf(path, it), it.name, it.size) })
                    picked = emptySet()
                },
            )
        }
    }
}

/** The way here from the drives; tapping a folder goes back to it. */
@Composable
private fun Trail(trail: List<Crumb>, onGo: (depth: Int) -> Unit) {
    val scroll = rememberScrollState()
    LaunchedEffect(trail, scroll.maxValue) { scroll.animateScrollTo(scroll.maxValue) }
    val colors = MaterialTheme.colorScheme
    Row(Modifier.fillMaxWidth().horizontalScroll(scroll).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
        (listOf("电脑") + trail.map { it.name }).forEachIndexed { depth, name ->
            val here = depth == trail.size
            if (depth > 0) Icon(MouseSarIcons.Forward, null, Modifier.size(14.dp), tint = colors.onSurfaceVariant)
            Text(
                name,
                Modifier.clip(CircleShape).then(if (here) Modifier else Modifier.clickable(role = Role.Button) { onGo(depth) }).padding(horizontal = 8.dp, vertical = 10.dp),
                color = if (here) colors.onSurface else colors.primary,
                style = MaterialTheme.typography.labelLarge, maxLines = 1,
            )
        }
    }
}

@Composable
private fun OrderMenu(order: PcOrder, onOrder: (PcOrder) -> Unit) {
    var open by remember { mutableStateOf(false) }
    Box {
        IconButton(onClick = { open = true }, modifier = Modifier.semantics { contentDescription = "排序"; stateDescription = order.label }, shapes = IconButtonDefaults.shapes()) { Icon(MouseSarIcons.Sort, null) }
        DropdownMenu(open, { open = false }) {
            PcOrder.entries.forEach {
                DropdownMenuItem(
                    text = { Text(it.label) },
                    onClick = { onOrder(it); open = false },
                    trailingIcon = if (it == order) ({ Icon(MouseSarIcons.Check, "正在用", Modifier.size(20.dp)) }) else null,
                )
            }
        }
    }
}

/** What the 电脑端 shows first: its usual folders and its drives. */
@Composable
private fun Drives(entries: List<PcEntry>, onOpen: (PcEntry) -> Unit) {
    val context = LocalContext.current
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp).padding(bottom = 24.dp), verticalArrangement = Arrangement.spacedBy(18.dp)) {
        val (drives, places) = entries.partition { it.kind == PcEntryKind.Drive }
        if (places.isNotEmpty()) SettingGroup("常用文件夹") { places.forEach { OpenRow(it, null, onOpen) } }
        if (drives.isNotEmpty()) SettingGroup("磁盘", note = "隐藏的文件和系统文件不显示。") {
            // As the drives' letters go, whatever the drives are called.
            drives.sortedBy { it.path }.forEach { OpenRow(it, "可用 ${Formatter.formatShortFileSize(context, it.size)}", onOpen) }
        }
    }
}

@Composable
private fun OpenRow(entry: PcEntry, subtitle: String?, onOpen: (PcEntry) -> Unit, modifier: Modifier = Modifier) = ListRow(
    entry.name, subtitle, if (entry.kind == PcEntryKind.Drive) MouseSarIcons.Drive else MouseSarIcons.Folder,
    onClick = { onOpen(entry) }, modifier = modifier, titleLines = 2,
) { Icon(MouseSarIcons.Forward, null, Modifier.size(20.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }

@Composable
internal fun FolderRows(entries: List<PcEntry>, picked: Set<String>, onFolder: (PcEntry) -> Unit, onFile: (PcEntry) -> Unit) {
    val context = LocalContext.current
    val colors = MaterialTheme.colorScheme
    val dates = remember { SimpleDateFormat("yyyy/M/d HH:mm", Locale.CHINA) }
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 4.dp, bottom = 16.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
        itemsIndexed(entries) { i, entry ->
            // One block with rounded ends, as a [SettingGroup], however long.
            val (top, bottom) = (if (i == 0) 20.dp else 0.dp) to if (i == entries.lastIndex) 20.dp else 0.dp
            val shape = Modifier.clip(RoundedCornerShape(top, top, bottom, bottom))
            val date = dates.format(Date(entry.time * 1000))
            if (entry.kind != PcEntryKind.File) {
                OpenRow(entry, date, onFolder, shape)
                return@itemsIndexed
            }
            val on = entry.name in picked
            ListRow(
                entry.name, "${Formatter.formatShortFileSize(context, entry.size)} · $date",
                if (PhoneFiles.mimeOf(entry.name).startsWith("image/")) MouseSarIcons.Photo else MouseSarIcons.File,
                onClick = { onFile(entry) }, titleLines = 3,
                modifier = shape.semantics { stateDescription = if (on) "已选" else "未选" },
            ) {
                Surface(
                    Modifier.size(24.dp).then(if (on) Modifier else Modifier.border(1.5.dp, colors.outline, CircleShape)),
                    CircleShape, if (on) colors.primary else colors.surfaceContainerLow,
                ) { if (on) Icon(MouseSarIcons.Check, null, Modifier.padding(4.dp), tint = colors.onPrimary) }
            }
        }
    }
}

@Composable
internal fun PickedBar(files: List<PcEntry>, all: Boolean, onClear: () -> Unit, onAll: () -> Unit, onDownload: () -> Unit) {
    val context = LocalContext.current
    Surface(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp), RoundedCornerShape(28.dp), MaterialTheme.colorScheme.surfaceContainerHigh) {
        Row(Modifier.heightIn(min = 56.dp).padding(start = 4.dp, end = 10.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClear, modifier = Modifier.semantics { contentDescription = "不选了" }, shapes = IconButtonDefaults.shapes()) { Icon(MouseSarIcons.Close, null, Modifier.size(20.dp)) }
            Column(Modifier.weight(1f)) {
                Text("已选 ${files.size} 个", style = MaterialTheme.typography.labelLarge)
                Text(Formatter.formatShortFileSize(context, files.sumOf { it.size }), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            if (!all) TextButton(onAll, shapes = ButtonDefaults.shapes()) { Text("全选") }
            Button(onDownload, shapes = ButtonDefaults.shapes()) { Text("拿到手机") }
        }
    }
}

@Composable
private fun UploadButton(onUpload: (List<Uri>) -> Unit) {
    // The folder may have changed by the time the user has chosen.
    val upload by rememberUpdatedState(onUpload)
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { if (it.isNotEmpty()) upload(it) }
    FilledTonalButton(onClick = { picker.launch(arrayOf("*/*")) }, modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp).heightIn(min = 52.dp), shapes = ButtonDefaults.shapes()) {
        Icon(MouseSarIcons.ArrowUp, null, Modifier.size(18.dp))
        Spacer(Modifier.size(8.dp))
        Text("把手机里的文件放到这里")
    }
}

/** That files are on their way; tapping goes to where they are listed. */
@Composable
private fun Moving(count: Int, onShow: () -> Unit) {
    val touches = remember { MutableInteractionSource() }
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 16.dp).clip(pressedShape(touches, resting = 20.dp, pressed = 12.dp)).clickable(touches, ripple(), role = Role.Button, onClick = onShow).padding(horizontal = 14.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp)
        Spacer(Modifier.size(12.dp))
        Text("正在传 $count 个文件", Modifier.weight(1f), style = MaterialTheme.typography.labelLarge)
        Text("看进度", style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.primary)
    }
}

@Composable
private fun Trouble(problem: String, onRetry: () -> Unit) = Message("现在打不开", problem) { FilledTonalButton(onRetry, shapes = ButtonDefaults.shapes()) { Text("重试") } }

@Composable
private fun Message(title: String, text: String, action: @Composable () -> Unit = {}) {
    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(32.dp),
        Arrangement.spacedBy(12.dp, Alignment.CenterVertically), Alignment.CenterHorizontally,
    ) {
        Icon(MouseSarIcons.Folder, null, Modifier.size(48.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(title, style = MaterialTheme.typography.titleMedium, textAlign = TextAlign.Center, overflow = TextOverflow.Ellipsis)
        Text(text, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center)
        action()
    }
}

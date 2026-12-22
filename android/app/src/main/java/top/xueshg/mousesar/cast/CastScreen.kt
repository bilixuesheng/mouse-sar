package top.xueshg.mousesar.cast

import android.graphics.Matrix
import android.graphics.SurfaceTexture
import android.view.Surface
import android.view.TextureView
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.calculateStartPadding
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import top.xueshg.mousesar.TouchpadArea
import top.xueshg.mousesar.connection.ConnectionManager
import top.xueshg.mousesar.core.cast.PictureTransform
import top.xueshg.mousesar.core.protocol.CastStarted
import top.xueshg.mousesar.core.protocol.CastStopped
import top.xueshg.mousesar.core.protocol.DisplayInfo
import top.xueshg.mousesar.core.protocol.DisplayList
import top.xueshg.mousesar.core.protocol.RequestDisplays
import top.xueshg.mousesar.core.protocol.StartCast
import top.xueshg.mousesar.core.protocol.StopCast
import top.xueshg.mousesar.settings.AppSettings
import top.xueshg.mousesar.settings.CAST_BITRATES
import top.xueshg.mousesar.settings.CAST_HEIGHTS
import top.xueshg.mousesar.settings.CAST_RATES

/** 输入方式 in 投屏模式. */
enum class CastInput(val label: String) { Touchpad("触控板输入"), Touchscreen("触屏输入"), Keyboard("键盘输入") }

/**
 * 投屏模式: the 电脑端 display, live, filling the screen. The chosen 输入方式 sits on top of it; with 缩放画面 on,
 * two fingers zoom and move the picture instead (that never reaches the 电脑端). 画面设置 picks the display,
 * resolution and bitrate.
 */
@Composable
fun CastScreen(contentPadding: PaddingValues) {
    val context = LocalContext.current
    val settings = AppSettings.get(context)
    val scope = rememberCoroutineScope()
    val connected = ConnectionManager.state.collectAsState().value as? ConnectionManager.State.Connected
    var displays by remember { mutableStateOf<List<DisplayInfo>>(emptyList()) }
    var started by remember { mutableStateOf<CastStarted?>(null) }
    /** Why there is no cast, as the 电脑端 or this page sees it; the player's own state is separate. */
    var refused by remember { mutableStateOf<String?>(null) }
    var input by remember { mutableStateOf(CastInput.Touchpad) }
    var zoomMode by remember { mutableStateOf(false) }
    var transform by remember { mutableStateOf(PictureTransform()) }
    var viewSize by remember { mutableStateOf(IntSize.Zero) }
    var showSettings by remember { mutableStateOf(false) }
    val player = remember { CastPlayer(scope) }
    val videoSize = player.videoSize

    fun startCast(list: List<DisplayInfo> = displays) {
        val display = list.firstOrNull { it.id == settings.castDisplayId } ?: list.firstOrNull { it.primary } ?: list.firstOrNull()
        refused = if (display == null) "电脑端没有可投屏的显示器" else null
        if (display == null) return
        player.compatible = settings.castCompatible
        ConnectionManager.send(listOf(StartCast(display.id, settings.castMaxHeight, settings.castBitrateKbps, settings.castFps)))
    }

    // (Re)start whenever the control connection is (re)established.
    LaunchedEffect(connected?.connection) {
        val connection = connected ?: return@LaunchedEffect
        player.target = Triple(connection.pc.host, connection.pc.port, connection.pc.fingerprint)
        started = null
        // Subscribe before asking, so the answer cannot slip past.
        launch(start = CoroutineStart.UNDISPATCHED) {
            ConnectionManager.incoming.collect { message ->
                when (message) {
                    is DisplayList -> {
                        displays = message.displays
                        if (started == null) startCast(message.displays)
                    }
                    is CastStarted -> {
                        started = message
                        player.want()
                    }
                    is CastStopped -> refused = message.reason
                    else -> Unit
                }
            }
        }
        ConnectionManager.send(listOf(RequestDisplays))
    }
    DisposableEffect(Unit) {
        onDispose {
            ConnectionManager.send(listOf(StopCast))
            player.stop()
        }
    }

    Box(Modifier.fillMaxSize().background(Color.Black).onSizeChanged { viewSize = it }) {
        AndroidView(
            factory = { ctx -> TextureView(ctx).apply { surfaceTextureListener = player.surfaceListener } },
            update = { view -> view.setTransform(pictureMatrix(transform, viewSize, videoSize)) },
            modifier = Modifier.fillMaxSize(),
        )

        val video = videoSize
        when {
            zoomMode && video != null -> Box(
                Modifier.fillMaxSize().pointerInput(video, viewSize) {
                    detectTransformGestures { centroid, pan, zoom, _ ->
                        transform = transform.gesture(
                            centroid.x, centroid.y, zoom, pan.x, pan.y,
                            viewSize.width.toFloat(), viewSize.height.toFloat(), video.width.toFloat(), video.height.toFloat(),
                        )
                    }
                },
            )
            input == CastInput.Touchpad -> TouchpadArea(ConnectionManager::send, Modifier.fillMaxSize())
            else -> CastInputOverlay(input, transform, viewSize, video, started, contentPadding)
        }

        (refused ?: player.state.describe())?.let { text ->
            val over = refused != null || player.state is VideoState.Ended
            Column(
                Modifier.align(Alignment.Center).padding(24.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                if (!over) CircularProgressIndicator(color = Color.White, modifier = Modifier.size(28.dp), strokeWidth = 3.dp)
                Text(text, color = Color.White, textAlign = TextAlign.Center)
                if (over) Button(onClick = { ConnectionManager.send(listOf(RequestDisplays)); player.stop(); started = null }) { Text("重试") }
            }
        }

        val direction = LocalLayoutDirection.current
        // The cast page's own toolbar: a translucent strip across the top of the picture.
        Row(
            Modifier
                .align(Alignment.TopStart)
                .fillMaxWidth()
                .background(Color.Black.copy(alpha = 0.45f))
                .padding(start = contentPadding.calculateStartPadding(direction) + 12.dp, top = contentPadding.calculateTopPadding() + 6.dp, end = 12.dp, bottom = 6.dp)
                .horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            CastInput.entries.forEach { method ->
                FilterChip(selected = input == method && !zoomMode, onClick = { input = method; zoomMode = false }, label = { Text(method.label) })
            }
            FilterChip(selected = zoomMode, onClick = { zoomMode = !zoomMode }, label = { Text("缩放画面") })
            if (transform.scale > 1f) {
                FilterChip(selected = false, onClick = { transform = PictureTransform() }, label = { Text("还原") })
            }
            FilterChip(selected = false, onClick = { showSettings = true }, label = { Text("画面设置") })
        }
    }

    if (showSettings) {
        CastSettingsDialog(displays, settings, onDismiss = { showSettings = false }) {
            showSettings = false
            // Another way of making the picture needs a new connection; anything else changes on this one.
            if (player.compatible != settings.castCompatible) player.stop()
            startCast()
        }
    }
}

/** Places the video in the TextureView: fitted, then zoomed and moved by [transform]. */
private fun pictureMatrix(transform: PictureTransform, view: IntSize, video: IntSize?): Matrix {
    val matrix = Matrix()
    if (video == null || view.width == 0 || view.height == 0) return matrix
    val rect = transform.pictureRect(view.width.toFloat(), view.height.toFloat(), video.width.toFloat(), video.height.toFloat())
    matrix.setScale(rect[2] / view.width, rect[3] / view.height)
    matrix.postTranslate(rect[0], rect[1])
    return matrix
}

/**
 * Owns the video connection: starts it once there is both a surface to draw on and a confirmed cast, and stops it
 * when either goes away. All of it on the main thread; [state] says how far it is.
 */
private class CastPlayer(private val scope: CoroutineScope) {
    var target: Triple<String, Int, String>? = null
    var compatible = false
    var videoSize by mutableStateOf<IntSize?>(null)
        private set
    var state by mutableStateOf<VideoState>(VideoState.Connecting)
        private set
    private var surface: Surface? = null
    private var stream: VideoStream? = null
    private var wanted = false

    val surfaceListener = object : TextureView.SurfaceTextureListener {
        override fun onSurfaceTextureAvailable(texture: SurfaceTexture, width: Int, height: Int) {
            surface = Surface(texture)
            update()
        }

        override fun onSurfaceTextureDestroyed(texture: SurfaceTexture): Boolean {
            stopStream()
            surface?.release()
            surface = null
            return true
        }

        override fun onSurfaceTextureSizeChanged(texture: SurfaceTexture, width: Int, height: Int) = Unit

        override fun onSurfaceTextureUpdated(texture: SurfaceTexture) {
            stream?.onPictureShown()
        }
    }

    /** The 电脑端 confirmed the cast: connect, unless a connection is already showing it. */
    fun want() {
        wanted = true
        update()
    }

    fun stop() {
        wanted = false
        stopStream()
    }

    private fun update() {
        val (host, port, fingerprint) = target ?: return
        val surface = surface ?: return
        if (!wanted || stream != null) return
        lateinit var mine: VideoStream
        mine = VideoStream(
            surface,
            compatible,
            onFormat = { w, h -> onMain(mine) { videoSize = IntSize(w, h) } },
            onState = { new ->
                onMain(mine) {
                    // A late "still waiting" must not cover up the picture.
                    if (!(new is VideoState.Waiting && state == VideoState.Playing)) state = new
                    if (new is VideoState.Ended) stream = null
                }
            },
        )
        stream = mine
        mine.start(scope, host, port, fingerprint)
    }

    /** Runs [action] on the main thread, if [from] is still the current connection by then. */
    private fun onMain(from: VideoStream, action: () -> Unit) {
        scope.launch(Dispatchers.Main) { if (stream === from) action() }
    }

    private fun stopStream() {
        stream?.close()
        stream = null
    }
}

/** What to say while there is no picture; null once there is one. */
private fun VideoState.describe(): String? = when (this) {
    VideoState.Connecting -> "正在连接画面…"
    is VideoState.Waiting -> if (frames == 0) "已连接，等待电脑端送来画面…" else "收到画面，正在解码…"
    VideoState.Playing -> null
    is VideoState.Ended -> reason ?: "电脑端关闭了画面连接"
}

@Composable
private fun CastSettingsDialog(displays: List<DisplayInfo>, settings: AppSettings, onDismiss: () -> Unit, onApply: () -> Unit) {
    var display by remember { mutableStateOf(settings.castDisplayId) }
    var height by remember { mutableStateOf(settings.castMaxHeight) }
    var bitrate by remember { mutableStateOf(settings.castBitrateKbps) }
    var fps by remember { mutableStateOf(settings.castFps) }
    var compatible by remember { mutableStateOf(settings.castCompatible) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("画面设置") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("显示器", style = MaterialTheme.typography.titleSmall)
                displays.forEach { d ->
                    val selected = display == d.id || (display !in displays.map { it.id } && d.primary)
                    Row(
                        Modifier.selectable(selected, onClick = { display = d.id }).padding(vertical = 2.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        RadioButton(selected, onClick = { display = d.id })
                        Text("${d.name}  ${d.width}×${d.height}")
                    }
                }
                Text("分辨率", style = MaterialTheme.typography.titleSmall)
                Options(CAST_HEIGHTS, height) { height = it }
                Text("帧率", style = MaterialTheme.typography.titleSmall)
                Options(CAST_RATES, fps) { fps = it }
                Text("码率", style = MaterialTheme.typography.titleSmall)
                Options(CAST_BITRATES, bitrate) { bitrate = it }
                Text("自动：网络变差时降低码率和分辨率，画面不断流。", style = MaterialTheme.typography.bodySmall)
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text("兼容方式", style = MaterialTheme.typography.titleSmall)
                        Text("电脑端不用显卡编码，最高 1080p 30 帧。画面不正常时打开。", style = MaterialTheme.typography.bodySmall)
                    }
                    Switch(compatible, onCheckedChange = { compatible = it })
                }
            }
        },
        confirmButton = {
            TextButton(onClick = {
                settings.castDisplayId = display
                settings.castMaxHeight = height
                settings.castBitrateKbps = bitrate
                settings.castFps = fps
                settings.castCompatible = compatible
                onApply()
            }) { Text("应用") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("取消") } },
    )
}

@Composable
private fun Options(options: List<Pair<Int, String>>, selected: Int, onSelect: (Int) -> Unit) {
    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        options.forEach { (value, label) -> FilterChip(selected = value == selected, onClick = { onSelect(value) }, label = { Text(label) }) }
    }
}

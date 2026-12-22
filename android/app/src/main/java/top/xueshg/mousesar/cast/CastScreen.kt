package top.xueshg.mousesar.cast

import android.graphics.Matrix
import android.graphics.SurfaceTexture
import android.view.Surface
import android.view.TextureView
import androidx.activity.compose.BackHandler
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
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
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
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

/** 输入方式 in 投屏模式. */
enum class CastInput(val label: String) { Touchpad("触控板输入"), Touchscreen("触屏输入"), Keyboard("键盘输入") }

private const val CAST_FPS = 60

/**
 * 投屏模式: the 电脑端 display, live, filling the screen. The chosen 输入方式 sits on top of it; with 缩放画面 on,
 * two fingers zoom and move the picture instead (that never reaches the 电脑端). 画面设置 picks the display,
 * resolution and bitrate. [onLeave] adds a way out to the toolbar, for when the tab bar is hidden.
 */
@Composable
fun CastScreen(contentPadding: PaddingValues, onLeave: (() -> Unit)? = null) {
    val context = LocalContext.current
    val settings = AppSettings.get(context)
    val scope = rememberCoroutineScope()
    val connected = ConnectionManager.state.collectAsState().value as? ConnectionManager.State.Connected
    var displays by remember { mutableStateOf<List<DisplayInfo>>(emptyList()) }
    var started by remember { mutableStateOf<CastStarted?>(null) }
    var videoSize by remember { mutableStateOf<IntSize?>(null) }
    var status by remember { mutableStateOf<String?>("正在打开画面…") }
    var input by remember { mutableStateOf(CastInput.Touchpad) }
    var zoomMode by remember { mutableStateOf(false) }
    var transform by remember { mutableStateOf(PictureTransform()) }
    var viewSize by remember { mutableStateOf(IntSize.Zero) }
    var showSettings by remember { mutableStateOf(false) }
    val player = remember { CastPlayer(scope) }

    fun startCast(list: List<DisplayInfo> = displays) {
        val display = list.firstOrNull { it.id == settings.castDisplayId } ?: list.firstOrNull { it.primary } ?: list.firstOrNull()
        if (display == null) {
            status = "电脑端没有可投屏的显示器"
            return
        }
        ConnectionManager.send(listOf(StartCast(display.id, settings.castMaxHeight, settings.castBitrateKbps, CAST_FPS)))
    }

    player.onFormat = { width, height -> videoSize = IntSize(width, height); status = null }
    player.onEnded = { error -> if (error != null) status = error }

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
                    is CastStopped -> status = message.reason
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

        status?.let {
            Text(it, color = Color.White, modifier = Modifier.align(Alignment.Center).padding(24.dp))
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
            if (onLeave != null) {
                BackHandler(onBack = onLeave)
                FilterChip(selected = false, onClick = onLeave, label = { Text("退出投屏") })
            }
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
            status = "正在切换…"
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
 * when either goes away.
 */
private class CastPlayer(private val scope: CoroutineScope) {
    var target: Triple<String, Int, String>? = null
    var onFormat: (Int, Int) -> Unit = { _, _ -> }
    var onEnded: (String?) -> Unit = {}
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
        override fun onSurfaceTextureUpdated(texture: SurfaceTexture) = Unit
    }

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
        stream = VideoStream(surface, { w, h -> onFormat(w, h) }) { error ->
            stream = null
            onEnded(error)
        }.also { it.start(scope, host, port, fingerprint) }
    }

    private fun stopStream() {
        stream?.close()
        stream = null
    }
}

@Composable
private fun CastSettingsDialog(displays: List<DisplayInfo>, settings: AppSettings, onDismiss: () -> Unit, onApply: () -> Unit) {
    var display by remember { mutableStateOf(settings.castDisplayId) }
    var height by remember { mutableStateOf(settings.castMaxHeight) }
    var bitrate by remember { mutableStateOf(settings.castBitrateKbps) }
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
                Options(listOf(0 to "原始", 1080 to "1080p", 720 to "720p", 480 to "480p"), height) { height = it }
                Text("码率", style = MaterialTheme.typography.titleSmall)
                Options(listOf(0 to "自动", 2000 to "2M", 5000 to "5M", 10_000 to "10M", 20_000 to "20M"), bitrate) { bitrate = it }
                Text("自动：网络变差时降低码率和分辨率，画面不断流。", style = MaterialTheme.typography.bodySmall)
            }
        },
        confirmButton = {
            TextButton(onClick = {
                settings.castDisplayId = display
                settings.castMaxHeight = height
                settings.castBitrateKbps = bitrate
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

package top.xueshg.mousesar.overlay

import android.app.PendingIntent
import android.content.Intent
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import top.xueshg.mousesar.MainActivity

/**
 * 通知栏快捷开关: a Quick Settings tile that opens or closes the 悬浮窗. Without the overlay permission it opens
 * the app instead, which guides the user to grant it.
 */
class FloatingTileService : TileService() {
    override fun onStartListening() {
        super.onStartListening()
        refresh()
    }

    override fun onClick() {
        super.onClick()
        when {
            FloatingWindowService.running.value -> FloatingWindowService.stop(this)
            FloatingWindowService.canShow(this) -> FloatingWindowService.start(this)
            else -> openApp()
        }
        refresh()
    }

    private fun refresh() {
        val tile = qsTile ?: return
        tile.state = if (FloatingWindowService.running.value) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        tile.updateTile()
    }

    private fun openApp() {
        val intent = Intent(this, MainActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            .putExtra(MainActivity.EXTRA_OPEN_FLOATING, true)
        if (Build.VERSION.SDK_INT >= 34) {
            startActivityAndCollapse(PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE))
        } else {
            @Suppress("DEPRECATION")
            startActivityAndCollapse(intent)
        }
    }
}

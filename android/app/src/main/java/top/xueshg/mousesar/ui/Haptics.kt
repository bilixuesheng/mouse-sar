package top.xueshg.mousesar.ui

import android.view.HapticFeedbackConstants
import android.view.View
import top.xueshg.mousesar.settings.AppSettings

/** A short vibration, unless 振动反馈 is off in 设置. */
fun View.buzz(kind: Int = HapticFeedbackConstants.CONTEXT_CLICK) {
    if (AppSettings.get(context).haptics) performHapticFeedback(kind)
}

package top.xueshg.mousesar.transfer

import android.app.Application
import android.content.pm.ActivityInfo
import androidx.activity.ComponentActivity
import androidx.activity.compose.LocalOnBackPressedDispatcherOwner
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.test.core.app.ApplicationProvider
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.rules.ExternalResource
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import top.xueshg.mousesar.connection.PairedPc
import top.xueshg.mousesar.core.protocol.PcEntry
import top.xueshg.mousesar.core.protocol.PcEntryKind.Drive
import top.xueshg.mousesar.core.protocol.PcEntryKind.File
import top.xueshg.mousesar.core.protocol.PcEntryKind.Folder
import top.xueshg.mousesar.core.protocol.PcEntryKind.Place
import top.xueshg.mousesar.ui.MouseSarTheme
import java.io.IOException

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34], qualifiers = "w400dp-h800dp-port")
class BrowseFoldersTest {
    @get:Rule(order = 0)
    val host = object : ExternalResource() {
        override fun before() {
            val app = ApplicationProvider.getApplicationContext<Application>()
            shadowOf(app.packageManager).addOrUpdateActivity(ActivityInfo().apply {
                name = ComponentActivity::class.java.name
                packageName = app.packageName
            })
        }
    }

    @get:Rule(order = 1)
    val compose = createComposeRule()

    private val disk = mutableMapOf(
        "" to listOf(PcEntry(Drive, "数据 (D:)", 1 shl 30, path = "D:\\"), PcEntry(Place, "桌面", path = "C:\\Users\\me\\Desktop")),
        "D:\\" to listOf(PcEntry(Folder, "照片"), PcEntry(File, "说明.txt", 10)),
        "D:\\照片" to listOf(PcEntry(File, "a.jpg", 100), PcEntry(File, "b.jpg", 200)),
    )
    private var broken: String? = null
    private var left = 0
    private val taken = mutableListOf<PcFile>()
    private var transfers by mutableStateOf(emptyList<Transfer>())
    private var pressBack = {}

    private fun show() = compose.setContent {
        val owner = LocalOnBackPressedDispatcherOwner.current!!
        pressBack = { owner.onBackPressedDispatcher.onBackPressed() }
        MouseSarTheme {
            BrowseFolders("pc", { path -> broken?.let { throw IOException(it) } ?: disk.getValue(path) }, transfers, { taken += it }, { _, _ -> }, { left++ })
        }
    }

    private fun tap(text: String) {
        compose.onNodeWithText(text).performClick()
        compose.waitForIdle()
    }

    private fun back() {
        compose.runOnIdle { pressBack() }
        compose.waitForIdle()
    }

    @Test
    fun `back goes up a folder at a time and then leaves`() {
        show()
        tap("数据 (D:)")
        tap("照片")
        compose.onNodeWithText("a.jpg").assertIsDisplayed()
        back()
        compose.onNodeWithText("说明.txt").assertIsDisplayed()
        tap("照片")
        tap("电脑")
        compose.onNodeWithText("桌面").assertIsDisplayed()
        assertEquals(0, left)
        compose.onNodeWithContentDescription("返回").performClick()
        compose.runOnIdle { assertEquals(1, left) }
    }

    @Test
    fun `picked files are fetched from where they are`() {
        show()
        tap("数据 (D:)")
        tap("照片")
        tap("b.jpg")
        compose.onNodeWithText("已选 1 个").assertIsDisplayed()
        // Back only lets go of them.
        back()
        compose.onNodeWithText("把手机里的文件放到这里").assertIsDisplayed()
        tap("b.jpg")
        tap("全选")
        tap("拿到手机")
        assertEquals(listOf(PcFile("D:\\照片\\a.jpg", "a.jpg", 100), PcFile("D:\\照片\\b.jpg", "b.jpg", 200)), taken)
        compose.onNodeWithText("把手机里的文件放到这里").assertIsDisplayed()
    }

    @Test
    fun `what was put into the folder shows up`() {
        show()
        tap("数据 (D:)")
        val sending = Transfer(1, PairedPc("pc", "电脑", "10.0.0.2", 47831), "新的.txt", 5, false, TransferState.Running, place = "D:\\")
        transfers = listOf(sending)
        compose.onNodeWithText("正在传 1 个文件").assertIsDisplayed()
        disk["D:\\"] = disk.getValue("D:\\") + PcEntry(File, "新的.txt", 5)
        transfers = listOf(sending.copy(state = TransferState.Done))
        compose.waitForIdle()
        compose.onNodeWithText("新的.txt").assertIsDisplayed()
    }

    @Test
    fun `a problem says why and can be tried again`() {
        broken = "电脑端没有开这个功能。"
        show()
        compose.onNodeWithText("电脑端没有开这个功能。").assertIsDisplayed()
        broken = null
        tap("重试")
        compose.onNodeWithText("桌面").assertIsDisplayed()
    }
}

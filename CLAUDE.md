# Mouse SAR

全称 Mouse Smart Android Replacement，平时一律简称 **Mouse SAR**。用安卓手机控制 Windows 电脑的鼠标、键盘和屏幕。

## 仓库结构与构建

- `windows/`：电脑端。`MouseSar.slnx` = `src/MouseSar.Core`（net10.0，协议、会话核心、桌面端口、投屏端口和互传端口接口、TLS 服务端、互传和浏览磁盘（`Transfer`）、投屏的发送/监视/降级和码率自适应）+ `src/MouseSar.Platform`（不含 XAML 的 Windows 适配器：屏幕和单个窗口的采集与 H.264 编码、触摸注入、独立光标的样式推断和渲染、剪贴板、单独控制窗口的后台输入和预览窗（`Windowing`，见 ADR 0003），鼠标换装（`SystemCursorLook`，见 ADR 0005））+ `src/MouseSar.App`（WinUI 3；`Background` 是常驻的部分：服务端、会话核心、光标、托盘、设置，主窗口第一次打开时才创建，关闭只是隐藏；左边是像微软商店的侧边栏，一页是 `MainWindow.xaml` 里的一个 `*Page`，新设置放进它该在的那一页，用 `SettingRow`；真实桌面端口）+ `src/MouseSar.Updater`（net48 小程序，应用内更新时等软件退出、把新文件改名到位、再打开它，见 ADR 0004）+ `tests/MouseSar.Core.Tests`（xUnit，含记录器适配器）。在 `windows/` 下：`dotnet test`、`dotnet build`。
  - 非 Windows 机器上：`dotnet test tests/MouseSar.Core.Tests` 和 `dotnet build src/MouseSar.Platform` 都能跑（Platform 开了 `EnableWindowsTargeting`）；App 的 XAML 只能在 Windows 上编译，改了 App 就看 CI 的 windows 任务。
  - `tools/MouseSar.DevPc`：假电脑端（真实的服务端和会话核心，桌面操作只打印，投屏播放一个 H.264 文件；数据目录里的 `clipboard.txt` 当剪贴板，有几个假窗口可以单独控制；放进 `outbox` 的文件会发给手机，收到的在 `received`；浏览磁盘总是开着，常用文件夹是 `desktop`），用来在任何系统上端到端试手机端；`tools/MouseSar.CastProbe` 和 `tools/MouseSar.CursorSheet` 在 CI 的 Windows 上跑，产物里有投屏录像和光标效果图；CastProbe 也检查剪贴板，并量投屏的帧距、延迟和整屏变化时单张画面的大小，单独投一个被挡住的窗口时的帧距（有东西在动、开着对话框、只有光标在动、完全不动），每种情形各线程用的 CPU 和每秒的内存垃圾，以及由手机画的独立光标和系统光标是否真的不在画面里、只有这样的光标在动时电脑是否不再发画面（产物里的 `system-cursors.png` 是发给手机的各种系统光标的样子），还有鼠标换装：真鼠标动、停、点击时图有没有跟着变、手指点屏幕时有没有消失、再动鼠标时有没有马上换回来、关掉后是否和原来一样、动和不动时各用多少 CPU（录像是 `cast-probe-mouse-look.h264`），改投屏后看它的数字；`tools/MouseSar.WindowProbe` 在 CI 上控制被完全挡住的 WinForms、WPF、文件夹和浏览器（Edge、Chrome、Firefox）窗口，产物里有投屏录像和预览窗截图，也在“电脑前很久没人动过”时检查被点的窗口不会自己跑到最前面，然后在另一个虚拟桌面上再试一遍；带 `touch` 参数时检查触屏输入：真鼠标是否回到原处并重新显示、长按是否有效、电脑屏幕上的独立光标是否跟着手指，产物里有 `touch-*.png`（红十字是手指落点，红圈是手指现在的位置），改触屏或光标后看它。`tools/MouseSar.AppProbe` 在 CI 上连着打包好的程序，量它在各种状态下的内存和 CPU，改常驻的部分后看它的数字。它也在真实窗口里看互传：慢慢传一个文件时进度条是不是滑过去的、“取消”按得慢也有没有用。`scripts/ci/try-config-folder.ps1` 在 CI 上翻一遍主窗口的每一页，再按真实界面上的按钮试鼠标换装、配置目录、接收文件夹和“只待在托盘”，产物里有 `page-*.png`（浅色和深色的每一页）和 `config-*.png` 截图。`scripts/ci/try-installer.ps1` 在 CI 上把安装包一页一页点过去，再在软件运行时升级（用安装包，以及像软件自己那样换文件，包括换不了时全部还原）和卸载；`scripts/ci/try-update.ps1` 在发布之后让一个旧版便携版自己更新到刚发布的版本，正常一次、连不上 GitHub 一次；这些脚本共用 `scripts/ci/windows.ps1`；安装脚本是 `windows/installer/MouseSar.iss`，改了它就看产物里的 `setup-*.png`。
- `android/`：手机端。`:core`（纯 Kotlin/JVM：协议、手势识别器、投屏画面和光标的位置、文件分块）+ `:app`（Compose）。各标签页切走后仍然保留、不重建（投屏除外，见 `ui/TabPages.kt`）：页面里只该在显示时做的事要跟着 `LifecycleStartEffect` 或 `LocalPageShown`，不能只靠离开组合。在 `android/` 下：`./gradlew test assembleDebug`（需要 `local.properties` 写 `sdk.dir`，或设置 `ANDROID_HOME`）。
- `protocol/`：两端测试都读的标准样例，改协议先改这里。`golden-samples.txt` 是控制连接的消息帧，`pairing-samples.txt` 是配对证明和二维码内容，`video-samples.txt` 是投屏视频连接的包。`release-key.pem` 是发布清单签名的公钥，两端都编译进去。
- CI：`.github/workflows/ci.yml` 每次推送都跑两端测试、编译 WinUI 电脑端和安卓 APK。
  - `scripts/ci/try-cast-on-android.py` 在 CI 的安卓 9 和 14 模拟器里装上 APK，连假电脑端，看投屏画面真的显示出来（竖屏、键盘打开、离开再回来、横屏），以及手机画的系统光标和独立光标跟着手指走、重新打开还记得选的是触屏；也检查底栏的玻璃跟着页面滚动变（安卓 12 以上；底栏照搬 Ghost Downloader，不给旧安卓单独画，玻璃库在安卓 9 上会停在滚动前的画面）、按住时气泡放大；改投屏的显示或底栏后看产物 `MouseSar-android-cast-*` 里的截图（底栏是 `bar.png`、`bar-held.png` 和拖到两个标签之间的 `bar-between.png`）。它试的是经过 R8 优化的包，和发布的一样；`scripts/ci/measure-smoothness.py` 接着在同一个模拟器上量启动、滚动、切页和打开页面要多久，和 0.8.3、最新正式版比，改了安卓界面后看产物里的 `smoothness.txt`。
- 版本号：只写在根目录 `VERSION`，两端和 CI 都读它；每次给用户新的安装包前都要加。发布的 tag 要和它一致。
- 发布：推 `v1.2.3` 形式的 tag 触发 `.github/workflows/release.yml`；脚本在 `scripts/release/`（测试：`python -m unittest discover -s scripts/release`）。需要的 Secrets 和本地等价命令见 `docs/release.md`。

## Agent skills

### Issue tracker

任务和规格书放在 GitHub Issues（bilixuesheng/mouse-sar），用 `gh` 操作。See `docs/agents/issue-tracker.md`.

### Triage labels

使用默认的五个标签（needs-triage / needs-info / ready-for-agent / ready-for-human / wontfix）。See `docs/agents/triage-labels.md`.

### Domain docs

单上下文：根目录 `GLOSSARY.md` + `docs/adr/`。See `docs/agents/domain.md`.

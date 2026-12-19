# Mouse SAR

全称 Mouse Smart Android Replacement，平时一律简称 **Mouse SAR**。用安卓手机控制 Windows 电脑的鼠标、键盘和屏幕。

## 仓库结构与构建

- `windows/`：电脑端。`MouseSar.slnx` = `src/MouseSar.Core`（net10.0，协议、会话核心、桌面端口接口）+ `src/MouseSar.App`（WinUI 3，真实桌面端口适配器、传输）+ `tests/MouseSar.Core.Tests`（xUnit，含记录器适配器）。在 `windows/` 下：`dotnet test`、`dotnet build`。
- `android/`：手机端。`:core`（纯 Kotlin/JVM：协议、手势识别器）+ `:app`（Compose）。在 `android/` 下：`./gradlew test assembleDebug`（需要 `local.properties` 写 `sdk.dir`，或设置 `ANDROID_HOME`）。
- `protocol/golden-samples.txt`：协议字节级标准样例，两端测试都读它。改协议先改这里。
- 发布：推 `v1.2.3` 形式的 tag 触发 `.github/workflows/release.yml`；脚本在 `scripts/release/`（测试：`python -m unittest discover -s scripts/release`）。需要的 Secrets 和本地等价命令见 `docs/release.md`。

## Agent skills

### Issue tracker

任务和规格书放在 GitHub Issues（bilixuesheng/mouse-sar），用 `gh` 操作。See `docs/agents/issue-tracker.md`.

### Triage labels

使用默认的五个标签（needs-triage / needs-info / ready-for-agent / ready-for-human / wontfix）。See `docs/agents/triage-labels.md`.

### Domain docs

单上下文：根目录 `GLOSSARY.md` + `docs/adr/`。See `docs/agents/domain.md`.

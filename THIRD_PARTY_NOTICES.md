# 第三方代码说明

## AndroidLiquidGlass（Apache-2.0）

`android/app/src/main/java/top/xueshg/mousesar/ui/liquid/` 下的 `LiquidTabs.kt`、`LiquidDrag.kt`、`LiquidGesture.kt`、`LiquidHighlight.kt` 基于 Kyant0 的 [AndroidLiquidGlass](https://github.com/Kyant0/AndroidLiquidGlass) 2.0.0 示例，经 [Ghost Downloader](https://github.com/XiaoYouChR/Ghost-Downloader-3) 安卓端改写（这几个文件在该项目里单独以 Apache-2.0 授权），再为 Mouse SAR 修改。按 Apache License 2.0 使用（全文见 [licenses/Apache-2.0.txt](licenses/Apache-2.0.txt)），每个文件开头保留了出处说明。

液态玻璃效果本身由依赖库 `io.github.kyant0:backdrop`（Apache-2.0）提供。

## Material Symbols（Apache-2.0）

安卓端底部栏的图标 `android/app/src/main/res/drawable/ic_tab_*.xml` 是 Google 的 [Material Symbols](https://github.com/google/material-design-icons)（Rounded，描线和实心两种），按 Apache License 2.0 使用。

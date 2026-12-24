# 发布流程

推送形如 `v1.2.3` 的 tag，`.github/workflows/release.yml` 会自动构建并发布 GitHub Release，产物：

| 文件 | 说明 |
| --- | --- |
| `MouseSar-<版本>-win-x64-setup.exe` | Windows 安装包（Inno Setup，中文界面，需要管理员权限；有 D 盘时默认装到 `D:\Program Files\Mouse SAR`，没有就装到 C 盘的同一个位置，装过的沿用原来的位置） |
| `MouseSar-<版本>-win-x64-portable.zip` | Windows 便携版，解压后运行 `MouseSar\MouseSar.exe` |
| `MouseSar-<版本>-win-x64-update.zip` | 电脑端应用内更新用：Mouse SAR 自己的文件，加上这个版本全部文件的 SHA256（`files.txt`） |
| `MouseSar-<版本>-android.apk` | 安卓 APK，用固定签名密钥签名 |
| `SHA256SUMS.txt` | 以上文件的 SHA256，`sha256sum` 格式（`<64 位小写十六进制>  <文件名>`，每行一个），应用内更新用它知道最新版本、校验下载的文件 |
| `SHA256SUMS.txt.sig` | 上面这份清单的签名（RSA + SHA-256，base64），用签 APK 的密钥签。两端用 `protocol/release-key.pem` 验证，所以镜像给的也能用，见 [ADR 0004](adr/0004-update-by-changed-files.md) |

发布之后，流程里的 `try-update` 任务会编译一个 0.0.1 的便携版，让它自己更新到刚发布的版本：一次正常更新，一次在连不上 GitHub 的情况下只靠镜像更新，截图在产物 `update-shots` 里。

先把根目录 `VERSION` 改成要发布的版本并合并，再推同名的 tag；或者在 GitHub 网页上打开 Actions → Release → Run workflow，分支选 `main`，版本取自 `VERSION`，tag 会随发布一起建好。不要用网页上的“新建 Release”，它会和这个流程重名。版本号来自 tag：`v<主>.<次>.<修订>`，次版本号和修订号必须小于 100。安卓 versionCode = 主×10000 + 次×100 + 修订，保证新版本能覆盖安装旧版本。

## 需要在 GitHub Secrets 里设置（Settings → Secrets and variables → Actions）

| Secret | 内容 |
| --- | --- |
| `ANDROID_KEYSTORE_BASE64` | 签名密钥库文件（.jks）的 base64 |
| `ANDROID_KEYSTORE_PASSWORD` | 密钥库密码 |
| `ANDROID_KEY_ALIAS` | 密钥别名 |
| `ANDROID_KEY_PASSWORD` | 密钥密码 |

生成一次、永久使用（丢了就无法覆盖安装旧版本，请自己另外备份，不要提交进仓库）：

```sh
keytool -genkeypair -keystore mousesar-release.jks -alias mousesar -keyalg RSA -keysize 4096 -validity 36500
base64 -w0 mousesar-release.jks   # 输出填进 ANDROID_KEYSTORE_BASE64
```

Windows 端暂不做代码签名，不需要额外 secret。

## 本地跑同样的步骤

```sh
python -m unittest discover -s scripts/release        # 发布脚本的测试
python scripts/release/release.py version v1.2.3       # name=1.2.3 / code=10203
```

```powershell
# 需要 Inno Setup 6（ISCC.exe）；没有的话加 -SkipInstaller 只出便携版
./scripts/release/build-windows.ps1 -Version 1.2.3 -OutDir dist
```

```sh
# 在 android/ 下；不设 MOUSESAR_KEYSTORE_FILE 等环境变量时 release APK 不签名
MOUSESAR_KEYSTORE_FILE=... MOUSESAR_KEYSTORE_PASSWORD=... MOUSESAR_KEY_ALIAS=... MOUSESAR_KEY_PASSWORD=... \
  ./gradlew assembleRelease -Pmousesar.versionName=1.2.3 -Pmousesar.versionCode=10203
```

```sh
python scripts/release/release.py checksums dist       # 写 dist/SHA256SUMS.txt
KEYSTORE_BASE64=... KEYSTORE_PASSWORD=... KEY_ALIAS=... KEY_PASSWORD=... \
  scripts/release/sign-list.sh dist/SHA256SUMS.txt     # 写 dist/SHA256SUMS.txt.sig
```


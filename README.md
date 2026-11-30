# TKTranslate

TKTranslate 是一个中英翻译客户端，基于 .NET 11、Avalonia 12 和 [TKCode.Arc](https://github.com/AIDotNet/TKCode.Arc) 开发，支持 Windows、macOS、Linux 和 Android。它调用 OpenAI 兼容的 `/chat/completions` 接口，以流式方式渲染 Markdown 译文。翻译行为移植自 tinta-translate。

<table>
  <tr>
    <td width="74%"><img src="https://github.com/user-attachments/assets/9c63c3c6-bad7-435a-bd8a-c97d7b96bb00" alt="桌面版（Windows，深色主题）" /></td>
    <td width="26%"><img src="https://github.com/user-attachments/assets/7f22487f-a9de-4b49-a7f5-d6b0eb897a30" alt="手机版（Android）" /></td>
  </tr>
  <tr>
    <td align="center">桌面版（Windows）</td>
    <td align="center">手机版（Android）</td>
  </tr>
</table>

## 下载安装

到 [Releases](https://github.com/sdcb/tk-translate/releases) 下载对应平台的安装包：

| 平台 | 安装包 | 说明 |
|---|---|---|
| Windows x64 / arm64 | `TKTranslate-<版本>-win-<arch>-setup.exe` | 默认为当前用户安装，不需要管理员权限；也可以在安装时选择为所有用户安装。另附解压即用的 `.zip`。 |
| macOS Apple 芯片 / Intel | `TKTranslate-<版本>-osx-<arch>.dmg` | 拖到「应用程序」即可。未签名的版本首次打开时，需要右键选择「打开」。 |
| Linux x64 | `TKTranslate-<版本>-linux-x64.run` | 执行 `chmod +x` 后运行；会询问安装目录，并创建启动器入口。另附 `.tar.gz`。 |
| Android | `TKTranslate-<版本>-android.apk` | 适用于 arm64 手机。 |

## 自动更新

- **检查时机**：应用启动 10 秒后检查一次 GitHub Releases，之后每 6 小时检查一次。在设置 →「关于与更新」里也可以手动检查，并选择是否接收预览版。
- **发现新版本时**：标题栏会出现「新版本 vX」，同时弹出一条提示。点开可以查看更新说明，然后点「更新并重启」。
- **更新过程**：下载本平台的安装包，核对文件大小；GitHub 提供了 SHA-256 摘要时也一并校验。之后静默安装并重启：
  - Windows：运行 Inno Setup 安装程序覆盖安装。
  - macOS：替换整个 `.app`。
  - Linux：用 `.run` 覆盖安装。
  - Android：交给系统安装器。
- **解压版**（zip / tar.gz）：只提示有新版本，并打开发布页，需要自行下载。

## 功能

- **自动识别**四种模式：中文词语、中文段落、英文词语、英文段落。中文翻成英文，英文翻成简体中文；单个词语会给出音标、释义和五个例句。
- **流式输出**：支持思考模型，推理内容实时显示，正文开始后替换掉。翻译过程中可以随时停止。
- **多个 AI 服务配置**，可以在标题栏切换。API Key 用系统提供的方式加密保存：

  | 平台 | 保存方式 |
  |---|---|
  | Windows | DPAPI |
  | macOS | 钥匙串 |
  | Linux | Secret Service；没有时退回到仅限本用户读写的本地文件 |
  | Android | Android Keystore |

- **历史记录**：支持搜索、按方向和日期筛选、单条删除和清空全部。手机上的历史记录从左侧抽屉滑出。
- **状态栏**：显示 token 用量、首字/正文延迟和 tok/s。
- 浅色/深色主题和强调色可以切换。

快捷键：Ctrl+Enter 翻译，Esc 停止，Ctrl+, 打开设置，Delete 删除选中的历史记录。

## 开发

```
dotnet build TKTranslate.slnx
dotnet run --project src/TKTranslate.Desktop
dotnet test tests/TKTranslate.Tests
```

| 目录 | 内容 |
|---|---|
| `src/TKTranslate.App` | 共享代码：界面、翻译、历史记录、更新 |
| `src/TKTranslate.Desktop` | 桌面版入口，以 NativeAOT 方式发布 |
| `src/TKTranslate.Android` | Android 版，需要先执行 `dotnet workload install android` |
| `tools/IconGen` | 生成各平台图标 |
| `packaging/`、`tools/package-*.sh` | 打包脚本 |

- 设置环境变量 `TKTRANSLATE_SHOTS=<目录>` 后，UI 测试会把截图保存到这个目录。
- 设置 `TKTRANSLATE_VERSION=0.0.1` 后，本地构建会把自己当作 0.0.1 版，可以用来演练更新流程。

## 发布

推送形如 `v1.2.3` 或 `v1.2.3-preview.1` 的 tag 后，`.github/workflows/release.yml` 会：

1. 构建所有平台的安装包。
2. 做冒烟测试：静默安装再卸载。
3. 创建 GitHub Release。

在 Actions 页面手动运行这个工作流，会做一次试运行：各个安装包作为单独的构建产物上传（直接就是 .exe、.zip、.dmg 等文件，不会再套一层 zip），不创建 Release。

以下签名都是可选的，通过仓库 secrets 配置：

| 平台 | Secrets | 说明 |
|---|---|---|
| Android | `ANDROID_KEYSTORE`、`ANDROID_KEYSTORE_PASSWORD`、`ANDROID_KEY_ALIAS` | 用 `tools/make-android-keystore.sh` 生成。不配置的话，CI 只能打出 debug 签名的 apk，应用内不会把它作为更新提供。 |
| macOS | `APPLE_CERTIFICATE`、`APPLE_CERTIFICATE_PASSWORD`、`APPLE_ID`、`APPLE_TEAM_ID`、`APPLE_APP_SPECIFIC_PASSWORD` | 签名并公证。 |

## 数据位置

| 内容 | Windows | Linux |
|---|---|---|
| AI 服务配置、历史记录、下载的更新包 | `%LOCALAPPDATA%\TKTranslate\` | `~/.local/share/TKTranslate/` |
| 主题、窗口位置 | `%APPDATA%\TKTranslate\settings.json` | `~/.config/TKTranslate/settings.json` |

macOS 上这些文件都在 `~/Library/Application Support/TKTranslate/` 下。

历史记录文件 `history.jsonl` 的格式与 tinta-translate v3 兼容。

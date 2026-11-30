# TKTranslate

基于 .NET 11、Avalonia 12 和 [TKCode.Arc](https://github.com/AIDotNet/TKCode.Arc) 的中英翻译桌面客户端，调用 OpenAI 兼容的 `/chat/completions` 接口，流式渲染 Markdown 译文。翻译行为移植自 tinta-translate。

## 功能

- **自动识别**四种模式：中文词语、中文段落、英文词语、英文段落。中文翻成英文，英文翻成简体中文；单个词语会给出音标、释义和五个例句。提示词内置，不可配置。
- **流式输出**：支持思考模型，推理内容先实时显示，正文开始后替换掉。翻译过程中可以随时停止（Esc）。
- **多个 AI 服务配置**：每个配置包含 Endpoint、Model 和 API Key，可在标题栏切换。API Key 用 Windows DPAPI 加密保存。
- **历史记录**：支持搜索、按方向和日期筛选、单条删除和清空全部。
- **状态栏**：显示 token 用量、首字/正文延迟和 tok/s。
- 浅色/深色主题和强调色可切换，窗口位置和分栏大小会被记住。

## 快捷键

| 按键 | 作用 |
|---|---|
| Ctrl + Enter | 翻译 |
| Esc | 停止 |
| Ctrl + , | 设置 |
| Delete | 删除选中的历史记录 |

## 构建与运行

```
dotnet build TKTranslate.slnx
dotnet run --project src/TKTranslate
dotnet test tests/TKTranslate.Tests
dotnet publish src/TKTranslate -c Release -r win-x64
```

设置环境变量 `TKTRANSLATE_SHOTS=<目录>` 后，UI 测试会把渲染出的截图保存到这个目录。

## 数据位置

| 文件 | 内容 |
|---|---|
| `%LOCALAPPDATA%\TKTranslate\providers.json` | AI 服务配置（Key 加密） |
| `%LOCALAPPDATA%\TKTranslate\history.jsonl` | 历史记录，格式兼容 tinta-translate v3 |
| `%APPDATA%\TKTranslate\settings.json` | 主题、窗口位置、分栏大小 |

# 安装 Codex Meter v1.1.0

适用于 Windows 10 / 11 x64、.NET Framework 4.8 和 Codex 桌面版。安装包内置独立的 Python 3.14 运行环境，直接读取普通与 Zstandard 压缩记录。无需另装 Python 或 Node.js，不修改系统 PATH。

## 在新电脑安装

1. [下载单文件安装器](https://raw.githubusercontent.com/linyaopeng16-beep/codex-usage-widget/main/docs/Codex-Meter-v1.1.0-win-x64.exe)，或直接复制这个 EXE 到目标电脑。无需解压或联网下载运行环境。安装器未签名，Windows 可能提示未知发布者。可对照 [SHA256-v1.1.0.txt](https://raw.githubusercontent.com/linyaopeng16-beep/codex-usage-widget/main/docs/SHA256-v1.1.0.txt) 核验文件，遵守设备的安全策略。
2. 以当前 Windows 用户双击 `Codex-Meter-v1.1.0-win-x64.exe`。安装完成后挂件会自动运行。希望下次登录也启动时，勾选「随 Windows 登录启动」并点「完成」。
3. 切回 Codex 桌面窗口，在右下角的百分比上悬停看用量，单击固定。点底部「用量与热力图」可查看概览和模型。两页都可以点左上角「返回明细」回到固定面板，所选天数会保留。点右上角 ×、徽章或面板外可收起。
4. 在 Codex 新对话中使用 `$token-usage` 可请求用量快照。新电脑需要先产生本地会话记录才有统计数据。

## 已装旧版

安装器会保留已有目录并停止安装。先在会话明细中点「退出挂件」，将原有的整个 `token-usage` 文件夹备份到技能目录外，再双击新版 EXE。请保留其他技能、Codex 日志与配置。指向相同安装位置的登录启动项可以继续用，无需重复勾选。

默认目录是 `%USERPROFILE%\.codex\skills\token-usage`。已设置 `CODEX_HOME` 时改用 `%CODEX_HOME%\skills\token-usage`。请使用本机普通目录，安装器会拒绝网络盘和经过链接的目录。

## 重新打开和卸载

- 退出后，双击安装目录中的 `widget\CodexUsageWidget.exe` 可重新启动。挂件只在 Codex 窗口位于前台时显示。
- 在资源管理器地址栏输入 `shell:startup`，只移除指向该挂件的 `CodexUsageWidget.lnk` 可关闭登录启动。
- 卸载时先退出挂件，移除它的登录启动快捷方式，然后移走该 `token-usage` 文件夹。如需清理汇总缓存，可另行移走 `%LOCALAPPDATA%\CodexUsageWidget\history-v1.json`。

## 数据范围

仅在本机读取 Codex 日志与用量记录。当前会话无法识别时可能标记为最近活跃会话或暂无数据。费用为 API 等值估算，实际扣费请以账单为准。内置运行环境的许可证见安装目录中的 `runtime\LICENSE.txt`。

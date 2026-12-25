# 在另一台 Windows 电脑上安装

## 准备

使用 Windows 10 或 11 x64、Codex 桌面版、.NET Framework 4.x、Python 3.11+ 和支持 Zstandard 的 Node.js，建议 Node.js 24 或更高版本。安装器会实测 Python 的 sqlite3 和 Node.js 的解压接口。缺少依赖会停止，不自动下载或改动 PATH。

## 安装

1. 把完整压缩包解压到本机文件夹。请保留 `Install.cmd`、`Install.ps1` 和 `token-usage` 的相对位置。
2. 以普通用户双击 `Install.cmd`。按回车跳过登录启动，输入 `Y` 才会给当前 Windows 用户添加登录启动快捷方式。安装成功后，本次会立即启动挂件。
3. 切到前台的 Codex 桌面窗口。鼠标悬停在右下角徽章上查看用量，单击固定明细，从明细进入历史面板。在 Codex 新对话中输入 `$token-usage` 使用技能。
4. 如遇脚本来源或组织策略限制，请先核实发布来源并按本机管理规则处理。启动脚本仅在本次 PowerShell 进程中使用 `RemoteSigned`，不会修改永久执行策略。

默认目录为 `%USERPROFILE%\.codex\skills\token-usage`。已设置 `CODEX_HOME` 时改用 `%CODEX_HOME%\skills\token-usage`。目标已存在时安装器拒绝覆盖。升级前先退出挂件并把旧版本备份到技能目录外。安装后请保留 `widget\runtime.json`，其中只存本机 Python 和 Node.js 路径。迁移到新电脑请使用原始发布包重新安装。

## 停用和卸载

- 临时停用可在明细面板点退出。需要恢复时双击安装目录中的 `widget\CodexUsageWidget.exe`。
- 关闭登录启动可在资源管理器地址栏输入 `shell:startup`，只移除指向本挂件的 `CodexUsageWidget.lnk`。
- 手动卸载先退出挂件、移除上述快捷方式，再移走这个 `token-usage` 文件夹。需要清理统计缓存时，可另行移走 `%LOCALAPPDATA%\CodexUsageWidget\history-v1.json`。保留 Codex 的会话和配置。

## 可选命令

在解压后的安装器目录打开 PowerShell。下面每一行都是独立示例。

```powershell
.\Install.cmd -CheckOnly
.\Install.cmd -NoStart -NoStartup
.\Install.cmd -Startup
.\Install.cmd -Destination "D:\临时 测试\token-usage" -NoStart -NoStartup
```

`-CheckOnly` 只检查文件与运行环境。`-NoStart` 跳过本次启动。`-Startup` 显式启用当前用户登录启动。`-NoStartup` 跳过登录启动设置，保留已有快捷方式。`-Destination` 是新建的完整目标目录，放在技能搜索路径外时 Codex 不会自动发现技能。命令行带参数时不会弹出选择提示。

## 数据范围

挂件只读取这台电脑的 Codex 记录。新设备还没有使用记录时，先在本机完成一次对话。当前会话识别依赖桌面版的导航日志和本地索引，无法识别时可能显示最近活跃会话或暂无数据。费用为参考估算，不代表账单。

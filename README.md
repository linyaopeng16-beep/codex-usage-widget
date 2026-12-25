# Codex Meter · Windows 用量挂件

[打开下载页与交互演示](https://linyaopeng16-beep.github.io/codex-usage-widget/)　·　[下载 Windows x64 一键安装版](https://raw.githubusercontent.com/linyaopeng16-beep/codex-usage-widget/main/docs/Codex-Meter-v1.1.0-win-x64.exe)　·　[安装说明](package/INSTALL.md)　·　[校验文件](https://raw.githubusercontent.com/linyaopeng16-beep/codex-usage-widget/main/docs/SHA256-v1.1.0.txt)

在 Codex 桌面窗口右下角查看上下文占用、Token 输入与输出、缓存命中率和人民币费用估算。鼠标悬停预览，单击固定，再点徽章或面板外收起。点明细底部「用量与热力图」切换历史和模型统计，再点左上角「返回明细」即可回到当前会话。

<table><tr><td align="center"><img alt="会话用量示例" src="docs/img/session.png" width="236"></td><td align="center"><img alt="历史热力图示例" src="docs/img/all.png" width="456"></td></tr></table>

上图由挂件使用虚构数据渲染。独立社区工具，与 OpenAI 无隶属关系。

## 在另一台电脑上使用

1. 准备 Windows 10 / 11 x64、.NET Framework 4.8 和 Codex 桌面版。**无需单独安装 Python 或 Node.js。**
2. 下载并双击 [Codex-Meter-v1.1.0-win-x64.exe](https://raw.githubusercontent.com/linyaopeng16-beep/codex-usage-widget/main/docs/Codex-Meter-v1.1.0-win-x64.exe)，安装后自动运行。需要登录时自动启动就勾选「随 Windows 登录启动」再点「完成」。此版本未签名，可用 [SHA256 校验文件](https://raw.githubusercontent.com/linyaopeng16-beep/codex-usage-widget/main/docs/SHA256-v1.1.0.txt) 核对下载。
3. 切回 Codex 窗口。安装包附带 `token-usage` 技能，新开对话输入 `$token-usage` 可以查看用量快照。

已有同名技能时安装器会停止。升级前请退出挂件并把旧目录备份到技能目录外，详见 [安装与卸载](package/INSTALL.md)。转发给另一台电脑只需发送 EXE 文件。

## v1.1.0 的改动

- 热力图和模型页新增「返回明细」。返回后保持固定，再打开历史时保留上次选择的时间范围。
- Windows 安装包包含独立的 Python 运行环境，使用内置 Zstandard 支持，不需要 Node.js。
- 保留 [v1.0.0 旧版 ZIP](docs/Codex-Meter-v1.0.0-win-x64.zip) 和 [旧版校验值](docs/SHA256.txt)。仅旧版需要系统 Python 和 Node.js。

## 数据与限制

- 挂件在本机读取 Codex 的导航日志、本地索引和用量文件，支持普通及 Zstandard 压缩记录。切换到其他应用时隐藏，不需要 API 密钥。
- 默认将匿名汇总保存在当前用户的 `%LOCALAPPDATA%\CodexUsageWidget\history-v1.json`。缓存只含统计数字、日期和模型名。不要将已安装目录或缓存转发给他人。
- 依赖桌面端日志格式。无法确认当前会话时会标注最近活跃会话，未记录用量的请求无法补算。历史可能包括归档、子线程及自动审查。生成速度和时间依据事件间隔估算。
- 费用基于 [本地价目快照](package/token-usage/scripts/rates.json) 和固定换算系数 6.7004（2026-12-25）。缺少写入单价时按输入单价的 1.25 倍估计，未知模型标记为未计价。数值仅供参考，实际扣费以账单为准。挂件无法读取订阅余额。

## 从源代码构建

在仓库根目录运行 Windows PowerShell。构建使用 .NET Framework 4.8 编译器，并从 [Python 官方发行页](https://www.python.org/downloads/release/python-31411/) 对应的地址获取 3.14.11 Windows x64 嵌入包，按固定 SHA256 校验。也可传入本地原始压缩包。

```powershell
.\build.ps1
# 已下载嵌入包时也可使用
.\build.ps1 -RuntimeZip .\python-3.14.11-embed-amd64.zip
```

构建自动测试多种缩放下的返回操作、统计读取、中文安装路径和防覆盖。验证通过后生成 `dist\Codex-Meter-v1.1.0-win-x64.exe` 和 `dist\SHA256.txt`。完整嵌入包及其 `runtime\LICENSE.txt` 随安装器分发。可用 `setup\Verify.ps1 -Installer <安装包路径>` 重跑隔离安装测试。

## 致谢

用量统计的思路参考了 [tytso/codex-token-usage](https://github.com/tytso/codex-token-usage)。Windows 发行版使用独立实现的本地统计模块，不需要安装或联网拉取上游插件。
# Codex Meter · Windows 用量挂件

[打开下载页与交互演示](https://linyaopeng16-beep.github.io/codex-usage-widget/)　·　[下载 Windows x64 安装包](https://linyaopeng16-beep.github.io/codex-usage-widget/Codex-Meter-v1.0.0-win-x64.zip)　·　[安装说明](package/INSTALL.md)　·　[校验文件](docs/SHA256.txt)

在 Codex 桌面窗口右下角查看上下文占用、Token 输入与输出、缓存命中率和人民币费用估算。鼠标悬停预览，单击固定，再点徽章或面板外收起。点明细底部「用量与热力图」切换历史和模型统计。

<table><tr><td align="center"><img alt="会话用量示例" src="docs/img/session.png" width="236"></td><td align="center"><img alt="历史热力图示例" src="docs/img/all.png" width="456"></td></tr></table>

上图由挂件使用虚构数据渲染。独立社区工具，与 OpenAI 无隶属关系。

## 在另一台电脑上使用

1. 准备 Windows 10 / 11 x64、Codex 桌面版、.NET Framework 4.x、Python 3.11 或更新版本及支持 Zstandard 的 Node.js（建议 24+）。
2. 下载上面的 **安装包**，全部解压后双击 `Install.cmd`。安装器检测本机依赖，不下载软件，不改 PATH。登录自动启动为可选项。
3. 切回 Codex 窗口。安装包包含 `token-usage` 技能，新开对话输入 `$token-usage` 可以查看用量快照。

如已存在同名技能，安装器会拒绝覆盖。升级、退出和卸载请查看 [INSTALL.md](package/INSTALL.md)。代码仓库中只跟踪源文件和编译好的发布 ZIP，直接使用请下载上方安装包。

## 数据与限制

- 挂件在本机读取 Codex 的导航日志、本地索引和用量文件，支持普通及 Zstandard 压缩记录。切换到其他应用时隐藏，不需要 API 密钥。
- 默认将匿名汇总保存在当前用户的 `%LOCALAPPDATA%\CodexUsageWidget\history-v1.json`。缓存只含统计数字、日期和模型名。安装器在目标机生成 `widget\runtime.json` 保存该机的运行环境路径。不要将已安装目录或缓存转发给他人。
- 依赖桌面端日志格式。无法确认当前会话时会标注最近活跃会话，未记录用量的请求无法补算。历史可能包括归档、子线程及自动审查。生成速度和时间依据事件间隔估算。
- 费用基于 [本地价目快照](package/token-usage/scripts/rates.json) 和固定换算系数 6.7004（2026-12-25）。缺少写入单价时按输入单价的 1.25 倍估计，未知模型标记为未计价。数值仅供参考，实际扣费以账单为准。挂件无法读取订阅余额。

## 从源代码构建

以普通用户在仓库根目录运行 Windows PowerShell。构建使用系统 .NET Framework 的 C# 编译器。构建完成后可在 `package` 目录中运行安装器。

```powershell
.\build.ps1
.\package\Install.cmd -CheckOnly
python -B -X utf8 -m unittest discover -s package/token-usage/scripts -p "test_*.py"
python -B -X utf8 -m unittest discover -s package/token-usage/widget -p "test_*.py"
```

## 致谢

用量统计的思路参考了 [tytso/codex-token-usage](https://github.com/tytso/codex-token-usage)。Windows 发行版使用独立实现的本地统计模块，不需要安装或联网拉取上游插件。
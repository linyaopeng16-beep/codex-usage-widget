# Codex Meter · Windows 用量挂件

[打开下载页与交互演示](https://linyaopeng16-beep.github.io/codex-usage-widget/)　·　[下载 Windows x64 一键安装版](https://linyaopeng16-beep.github.io/codex-usage-widget/Codex-Meter-v1.6.0-win-x64.exe)　·　[安装说明](package/INSTALL.md)　·　[校验文件](https://linyaopeng16-beep.github.io/codex-usage-widget/SHA256-v1.6.0.txt)

在 Codex 桌面窗口右下角查看上下文占用、Token 输入与输出、缓存命中率和人民币费用估算。鼠标悬停预览，单击固定，再点徽章或面板外收起。点明细底部「用量与热力图」，可切换本机、账号和多设备统计。点左上角「返回明细」回到当前会话。

<table><tr><td align="center"><img alt="会话用量示例" src="docs/img/session.png" width="236"></td><td align="center"><img alt="历史热力图示例" src="docs/img/all.png" width="456"></td></tr></table>

上图用虚构数据演示本机统计。独立社区工具，与 OpenAI 无隶属关系。

## 选择统计范围

打开「用量与热力图」，三种视图都支持「全部」「30 天」和「7 天」。点击右上角的刷新按钮可重新查询，切换时间范围时复用已读取的数据。

- **本机统计**（默认）按这台电脑上的 Codex 记录统计。可离线查看概览、模型和会话，按对话查看用量与费用估算。
- **账号统计**显示当前登录账号的累计 Token、单日峰值和每日热力图。服务返回额度信息时，还能看到剩余百分比。要看具体模型或会话，请切回「本机统计」。
- **多设备统计**（默认关闭）列出各台电脑的 Token 用量，按响应去重后显示今日和所选时段的合计。只包括已接入并同步的记录，请勿再加上账号用量。

仅在选择「账号统计」后，挂件才通过本机的 Codex CLI 联网查询账号用量。请先在 Codex 中登录，所用版本需支持 [`account/usage/read`](https://learn.chatgpt.com/docs/app-server#7-token-usage-chatgpt)。挂件不代为登录，不读取密钥文件，也不将账号统计写入本地缓存。

刷新账号用量时，面板会保留已显示的结果。查询期间重复点击刷新不会追加请求。

账号用量按官方返回的日期和 Token 数显示，数据可能延迟。右上角的时间表示挂件何时查询，官方统计可能还没更新。若官方当日数低于本机，面板会同时显示本机当日用量供对照，账号数字仍保留官方原值。两边的日期分界可能不同，缺少记录也不代表当天用量为零。请勿相加或用差额推算其他电脑的用量。

## 在多台电脑上同步用量

1. 在自己的私有网盘中建一个专用文件夹，例如 OneDrive 下的「Codex 用量」。确认每台电脑都能打开这个文件夹的本地副本。仅在两台电脑上创建同名文件夹无法同步。
2. 每台电脑都升级到 v1.6.0 或更高版本，使用同一个 ChatGPT 账号和工作区，打开一条已有用量的本地 Codex 对话。
3. 进入「用量与热力图」→「多设备统计」→「选择同步文件夹」，在每台电脑上选择上述文件夹。等网盘同步完成后查看设备列表。

**统计范围**　挂件按所选对话对应的 ChatGPT 用户和工作区区分记录，跳过无法确认归属或缺少响应 ID 的用量。日期按当前电脑的本地时间划分。同一条响应出现在两台电脑上时，两边各自的数字都包含它，合计只算一次。

**同步与流量**　首次同步写入可识别的历史用量。挂件运行时约每 20 秒检查一次，有新增用量才更新对应的数据块，空闲时不反复写入。当前对话的账号或工作区无法确认或与绑定不符时会暂停。重新打开对应的本地对话，目录恢复可用后会继续同步。每条记录占 24 字节，每块另有 4 字节校验值。新增一条只需写入一个小块，最多 3,076 字节。实际流量和跨设备延迟取决于同步服务。

**隐私与停用**　同步文件夹下的 `CodexMeter/v1` 只保存随机设备号、账号分组和响应的哈希值、时间及 Token 数，不含对话内容、原始账号或响应 ID、登录凭据、电脑名或模型名。挂件不加密这些文件，请勿选择公开或与他人共享的目录。本机配置保存在 `%LOCALAPPDATA%\CodexUsageWidget\devices-v1.json`。可点「更换目录」重新选择，或点「停止同步」解除本机绑定。停用不会删除已同步的数据。

## 按对话查看用量

在「本机统计」视图中点「会话」。每行显示会话标题、最近一笔用量记录的本地时间、Token 总数和人民币费用估算。长标题可悬停展开。

- 鼠标移到可打开的会话上时，标题会变蓝并显示箭头。单击这一行，挂件会收起并请求 Codex 打开对应对话。同名对话按会话 ID 区分。
- 跳转使用 Codex 的本地链接 `codex://threads/<thread-id>`，需 Windows 已关联 Codex 桌面客户端。归档对话也会请求打开，挂件不会更改归档状态。后台任务或缺少本地索引的记录只显示用量。
- 选择「全部」「30 天」或「7 天」。跨越多个日期的对话只计入所选期间内的记录。
- 点击列名按最近使用、Token 或费用降序排列。每页 6 条，可用滚轮或底部箭头翻页。
- 默认显示有用量记录的对话，含归档。勾选「含后台任务」可同时查看子任务、自动审查等记录，合计对应同一时期的概览。跨会话重复的请求只计算一次。
- 没有参考价格的记录显示「未计价」。金额后有 `+` 表示只统计了能计价的部分，实际费用以账单为准。
- 按会话 ID 匹配 Codex 侧栏名称，归档对话在时间旁标记「已归档」。改名后点刷新即可同步。仅有附件说明的对话按图片或文件编号，标题含本地盘符路径时隐藏路径。若无可用名称则显示编号。
- 标题和会话 ID 仅在本机使用，不写入汇总缓存。没有用量记录的对话不列为零费用。

<img src="docs/img/sessions.png" alt="按会话列出 Token 和人民币估算费用，示例数据" width="480">

## 在另一台电脑上使用

1. 准备 Windows 10 / 11 x64、.NET Framework 4.8 和 Codex 桌面版。**无需单独安装 Python 或 Node.js。**
2. 下载并双击 [Codex-Meter-v1.6.0-win-x64.exe](https://linyaopeng16-beep.github.io/codex-usage-widget/Codex-Meter-v1.6.0-win-x64.exe)，安装后自动运行。需要登录时自动启动就勾选「随 Windows 登录启动」再点「完成」。此版本未签名，可用 [SHA256 校验文件](https://linyaopeng16-beep.github.io/codex-usage-widget/SHA256-v1.6.0.txt) 核对下载。
3. 切回 Codex 窗口。安装包附带 `token-usage` 技能，新开对话输入 `$token-usage` 可以查看本机用量快照。

转发给另一台电脑只需发送 EXE 文件。[安装、升级与卸载](package/INSTALL.md)

## 自动检查与一键升级

- **已经安装 v1.0.0 或 v1.1.0** 时，先下载并双击一次 [v1.6.0 安装器](https://linyaopeng16-beep.github.io/codex-usage-widget/Codex-Meter-v1.6.0-win-x64.exe)，在弹出的升级窗口点「一键升级」。老版本本身没有检查更新的功能。
- **从 v1.2.0 开始**，挂件启动约 10 秒后在 Codex 前台检查一次，此后每 6 小时检查。也可点明细底部「检查更新」。有新版时，徽章会出现蓝点，明细底部会显示目标版本和「一键升级」。点击才会下载安装包。
- 升级先核对文件大小和 SHA256，再离线自检。确认新版可以运行后，安装器才关闭旧挂件，备份旧目录并启动新版。新版启动失败时尝试恢复旧目录和原进程。登录启动快捷方式和本地统计缓存保持不变。
- 默认备份位置为 `%USERPROFILE%\.codex\token-usage-backups`。自定义主目录时为 `%CODEX_HOME%\token-usage-backups`。备份包含原目录的全部内容，每次升级会保留一份。自行改过的文件可从备份取回。
- 遇到更高或相同版本、无法识别的同名目录时，安装器停止并保留原文件。自定义技能请先退出挂件，单独备份并移走旧目录再安装。

检查更新和下载安装包时需要联网。挂件通过 HTTPS 请求本项目 GitHub 上的版本清单，连接失败时会尝试 GitHub Pages。更新请求不附带会话、路径、用量或设备标识。安装包没有 Windows 代码签名，SHA256 仅用于检查文件与发布清单是否一致。

<details><summary>查看升级提示示例</summary>

<img src="docs/img/offer.png" alt="示例中可点击一键升级" width="268">

图中版本号为演示数据。历史下载包括 [v1.5.1 一键安装版](docs/Codex-Meter-v1.5.1-win-x64.exe)、[v1.5.0 一键安装版](docs/Codex-Meter-v1.5.0-win-x64.exe)、[v1.4.0 一键安装版](docs/Codex-Meter-v1.4.0-win-x64.exe)、[v1.3.1 一键安装版](docs/Codex-Meter-v1.3.1-win-x64.exe)、[v1.3.0 一键安装版](docs/Codex-Meter-v1.3.0-win-x64.exe)、[v1.2.0 一键安装版](docs/Codex-Meter-v1.2.0-win-x64.exe)、[v1.1.0 一键安装版](docs/Codex-Meter-v1.1.0-win-x64.exe) 和 [v1.0.0 ZIP](docs/Codex-Meter-v1.0.0-win-x64.zip)。

</details>

## 数据与限制

- 挂件在本机读取 Codex 的导航日志、本地索引和用量文件，支持普通及 Zstandard 压缩记录。切换到其他应用时隐藏，不需要 API 密钥。
- 默认将本机统计的匿名汇总保存在当前用户的 `%LOCALAPPDATA%\CodexUsageWidget\history-v1.json`。缓存只含统计数字、日期和模型名。不要将已安装目录或缓存转发给他人。
- 依赖桌面端日志格式。无法确认当前会话时会标注最近活跃会话，未记录用量的请求无法补算。历史可能包括归档、子线程及自动审查。生成速度和时间依据事件间隔估算。
- 费用基于 [本地价目快照](package/token-usage/scripts/rates.json) 和固定换算系数 6.7004（2026-12-25）。缺少写入单价时按输入单价的 1.25 倍估计，未知模型标记为未计价。数值仅供参考，实际扣费以账单为准。账号剩余额度以官方返回的百分比为准。

## 从源代码构建

在仓库根目录运行 Windows PowerShell。构建使用 .NET Framework 4.8 编译器，并从 [Python 官方发行页](https://www.python.org/downloads/release/python-31411/) 对应的地址获取 3.14.11 Windows x64 嵌入包，按固定 SHA256 校验。也可传入本地原始压缩包。

```powershell
.\build.ps1
# 已下载嵌入包时也可使用
.\build.ps1 -RuntimeZip .\python-3.14.11-embed-amd64.zip
```

构建自动测试多种缩放下的返回操作、统计读取、中文安装路径和防覆盖。验证通过后生成 `dist\Codex-Meter-v1.6.0-win-x64.exe` 和 `dist\SHA256.txt`。完整嵌入包及其 `runtime\LICENSE.txt` 随安装器分发。可用 `setup\Verify.ps1 -Installer <安装包路径>` 重跑隔离安装测试。

## 发布后续更新

1. 修改根目录 `VERSION` 为更高的三段版本号。同步更新发布说明和官网静态文案。
2. 在 Windows PowerShell 运行 `.\stage-release.ps1`，也可以传入 `-RuntimeZip`。它会先构建并验证新版，然后在 `docs` 中写入带版本的 EXE、SHA256 校验文件和 [latest.json](docs/latest.json)。版本号须递增。
3. 将源代码与这三个文件在同一个提交中推送到 `main`，再将 `docs` 内容同步到 `gh-pages` 根目录。不要覆盖旧版本的 EXE。客户端从固定仓库地址读取清单，文件名由版本号生成。仅提交源代码或创建 GitHub Release 不会触发升级提示。
4. 可在发布前用 `.\setup\VerifyUpgrade.ps1` 运行回滚测试。使用 `.\setup\RunMigrationTest.ps1 -OldInstaller <旧版绝对路径> -Installer <新版绝对路径>` 验证隔离升级。两个测试只使用临时目录及模拟窗口。

## 致谢

用量统计的思路参考了 [tytso/codex-token-usage](https://github.com/tytso/codex-token-usage)。Windows 发行版使用独立实现的本地统计模块，不需要安装或联网拉取上游插件。

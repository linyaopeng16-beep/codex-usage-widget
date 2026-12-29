# Codex Meter · Windows 用量挂件

简体中文 · [English](README.en.md)

[下载 Windows x64 一键安装版 v1.7.7](https://linyaopeng16-beep.github.io/codex-usage-widget/Codex-Meter-v1.7.7-win-x64.exe) · [备用下载](releases/v1.7.7.md#github-api) · [试用与反馈](#试用与反馈) · [交互演示](https://linyaopeng16-beep.github.io/codex-usage-widget/) · [安装说明](package/INSTALL.md) · [SHA256 校验文件](https://linyaopeng16-beep.github.io/codex-usage-widget/SHA256-v1.7.7.txt)

在 Codex 桌面窗口右下角查看上下文占用、Token 输入与输出、缓存命中率和人民币费用估算。鼠标悬停预览，单击固定，再点徽章或面板外收起。点明细底部「用量与热力图」，可在本机和账号统计之间切换。点左上角「返回明细」回到当前会话。

<table><tr><td align="center"><img alt="会话用量示例" src="docs/img/session.png" width="236"></td><td align="center"><img alt="历史热力图示例" src="docs/img/all.png" width="456"></td></tr></table>

上图用虚构数据演示本机统计。独立社区工具，与 OpenAI 无隶属关系。

## 试用与反馈

1. 按[安装说明](package/INSTALL.md)安装，挂件会自动启动。把 Codex 桌面窗口切到前台，打开一个已有回复的会话。新会话请先等一次回复完成。
2. 单击右下角的百分比，查看「上下文已用」。上图已用 33%，约剩 67%。若显示「—」，表示缺少数据。
3. 看「累计 Token」和下方「Token 用量」，了解本次会话到目前为止用了多少 Token。若标题是「最近活跃会话」，挂件还无法确认当前对话，显示的数字可能来自另一条会话。

切换对话时，挂件约每 0.25 秒检查一次当前会话。识别到切换后先清除旧读数，再显示新对话的用量。从另一条对话创建的会话也能按当前会话 ID 读取。新对话需要等 Codex 写入首条用量记录。

**[v1.7.7 新增功能](releases/v1.7.7.md)** · 新装默认勾选「随 ChatGPT / Codex 启动」和「自动升级」，点「完成」保存。使用 v1.7.6 时，先点「检查更新」→「一键升级」，再在完成窗口勾选「自动升级」并点「完成」。

**[上下文余量与额度重置时间](releases/v1.7.6.md)** · 以下两项复用现有数据，无需额外请求或权限。

- 会话明细里的「上下文剩余」根据最近一次有效用量和窗口上限，估算当前对话还剩多少空间，显示百分比和大约可用的 Token 数。上下文空间与账号额度无关。
- 在「账号统计」里，5 小时和每周额度卡片会按本地时间显示下次重置的日期和时间。官方未返回有效时间时，挂件会省略该项。额度以查询时为准，点击右上角的刷新按钮可更新。

**哪一步最费劲？这些数字有没有帮你决定何时切换会话？** [提交试用反馈](https://github.com/linyaopeng16-beep/codex-usage-widget/issues/new?template=feedback.yml)时，只需描述一个具体场景和有用或卡住的地方。遇到故障请[报告问题](https://github.com/linyaopeng16-beep/codex-usage-widget/issues/new?template=bug.yml)，也可以先[查看已有 Issues](https://github.com/linyaopeng16-beep/codex-usage-widget/issues)。

GitHub Issues 公开可见。请勿粘贴聊天内容、原始日志、密钥或登录凭据。截图选填，请先遮挡账号、路径和会话标题。

## 查看上下文压缩记录

单击右下角的百分比，固定会话明细。在「上下文已用」下方的「上下文压缩记录」里，可以查看这条对话的压缩总次数和最近一次压缩的本地日期与时间，精确到秒。有多条记录时，点击左右箭头或在记录区滚动鼠标滚轮即可逐条查看。

压缩前取事件前最后一条有效用量，压缩后取事件后第一条有效用量。两者分别除以当时的上下文窗口上限，百分比保留两位小数。某一侧缺少数据时，挂件保留已知信息，不推算缺失值。

挂件只统计本机会话日志明确记录的压缩事件。没有记录或面板标注为「最近活跃会话」时，这一栏会隐藏。仅凭占用率下降无法判定发生过压缩。压缩会释放上下文空间，已累计的 Token 用量不会因此减少。

## 切换本机和账号统计

打开「用量与热力图」，选择「本机统计」或「账号统计」。两种视图都支持「全部」「30 天」和「7 天」。点击右上角的刷新按钮可重新查询，切换时间范围时复用已读取的数据。

- **本机统计**（默认）按这台电脑上的 Codex 记录统计。可离线查看概览、模型和会话，按对话查看用量与费用估算。
- **账号统计**显示当前登录账号的累计 Token、单日峰值和每日热力图。服务返回额度信息时，还能看到剩余百分比。要看具体模型或会话，请切回「本机统计」。

账号统计的人民币费用按所选时段内本机已计价的费用除以对应 Token 数，再乘以账号 Token 数。悬停热力格可查看当天估算。账号总额和每日估算都四舍五入到整元，本机会话明细保留原有精度。「全部」优先用账号累计数，缺少累计数时只计算近 26 周有记录的日期。近 7 天和 30 天也只计算有记录的日期。用量大于零但缺少有效均价时显示「未计价」，明确记录为零时显示 ¥0。不同设备的模型和缓存使用比例可能不同，金额仅供参考，实际扣费以账单为准。

仅在选择「账号统计」后，挂件才通过本机的 Codex CLI 联网查询账号用量。请先在 Codex 中登录，所用版本需支持 [`account/usage/read`](https://learn.chatgpt.com/docs/app-server#7-token-usage-chatgpt)。挂件不代为登录，不读取密钥文件，也不将账号统计写入本地缓存。

首次打开账号统计时，先显示 Token 数和热力图，再补充额度。同一统计面板内切换标签会复用正在进行的查询和 30 秒内的结果。返回明细或关闭面板后重新打开会再次查询。手动刷新时保留已显示的结果，重复点击不会追加请求。

账号用量按官方返回的日期和 Token 数显示，数据可能延迟。右上角的时间表示挂件何时查询，官方统计可能还没更新。若官方当日数低于本机，面板会同时显示本机当日用量供对照，账号数字仍保留官方原值。两边的日期分界可能不同，缺少记录也不代表当天用量为零。请勿相加或用差额推算其他电脑的用量。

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
2. 下载 [Codex-Meter-v1.7.7-win-x64.exe](https://linyaopeng16-beep.github.io/codex-usage-widget/Codex-Meter-v1.7.7-win-x64.exe)。安装器未签名，请遵守设备安全策略。在下载目录用 PowerShell 运行下面的命令，核对结果与 [SHA256 校验文件](https://linyaopeng16-beep.github.io/codex-usage-widget/SHA256-v1.7.7.txt) 第一列的 64 个字符。如果不一致，请勿运行安装器。

   ```powershell
   (Get-FileHash -Algorithm SHA256 .\Codex-Meter-v1.7.7-win-x64.exe).Hash.ToLowerInvariant()
   ```

3. 双击安装器。挂件安装后立即运行。在完成窗口检查启动和升级选项，点「完成」保存。
4. 切回 Codex 窗口。安装包附带 `token-usage` 技能，新开对话输入 `$token-usage` 可以查看本机用量快照。

### 随 ChatGPT / Codex 启动和自动升级

**全新安装** · 「随 ChatGPT / Codex 启动」和「自动升级」默认勾选，可分别取消。「随 Windows 登录启动」仍需单独勾选。点「完成」保存。即使两种启动方式都开启，同一用户会话也只运行一个挂件。

**升级或修改设置** · 升级保留已有启动设置。从 v1.7.6 或更早版本升级时，「自动升级」默认关闭。要开启它，请在升级完成窗口勾选并点「完成」。以后重新打开与已安装挂件匹配的同版安装包即可调整这两项，无需重装。

开启「自动升级」后，只有定时检查发现新版，且 GitHub Pages 与 GitHub Raw 两份清单的版本、大小和 SHA256 一致时，挂件才会自动下载安装包。安装包仍未签名。挂件核对大小和 SHA256 后，安装器离线自检、备份旧目录并重启挂件，客户端保持运行。若自动升级失败并回退，挂件不会自动重试同一版本。只有一份有效清单或两份清单不一致时，可手动升级。点击「检查更新」只显示结果。

「随 ChatGPT / Codex 启动」通过 Windows 任务计划程序响应受支持的打包版桌面客户端启动事件。若系统不支持该事件或不允许创建任务，可用登录启动或手动打开挂件。关闭时请在任务计划程序中找到 `Codex Meter - Start with Codex`，确认它指向当前挂件后再禁用。卸载时只移除已核对的挂件任务。

转发给另一台电脑只需发送 EXE 文件。[安装、升级与卸载](package/INSTALL.md)

## 自动检查与一键升级

- **已经安装 v1.0.0 或 v1.1.0** 时，先下载并双击一次 [v1.7.7 安装器](https://linyaopeng16-beep.github.io/codex-usage-widget/Codex-Meter-v1.7.7-win-x64.exe)，在弹出的升级窗口点「一键升级」。老版本本身没有检查更新的功能。
- **从 v1.2.0 开始**，挂件启动约 10 秒后在 Codex 前台检查一次，此后每 6 小时检查。也可点明细底部「检查更新」。手动升级时，看到徽章上的蓝点后，打开明细确认目标版本，点「一键升级」下载安装包。
- 在挂件内升级时，挂件先核对下载文件的大小和 SHA256。手动下载请按上面的步骤自行校验。两种方式都会先离线自检，确认新版可以运行后，安装器才关闭旧挂件，备份旧目录并启动新版。新版启动失败时尝试恢复旧目录和原进程。登录启动快捷方式和本地统计缓存保持不变。
- 默认备份位置为 `%USERPROFILE%\.codex\token-usage-backups`。自定义主目录时为 `%CODEX_HOME%\token-usage-backups`。备份包含原目录的全部内容，每次升级会保留一份。自行改过的文件可从备份取回。
- 已安装相同或更高版本、同名目录无法识别时，安装器保留原文件。版本相同且挂件程序与安装包一致时，仍可调整随客户端启动和自动升级设置。自定义技能请先退出挂件，单独备份并移走旧目录再安装。

**检查版本**时，挂件通过 HTTPS 同时读取 GitHub Pages 和 GitHub Raw 的清单，选择较新的有效版本。同版本优先 Pages。一端超时或清单无效时使用另一端，两端都不可用时停止本次检查。

**下载安装包**时，挂件先用选中清单的来源，遇到网络错误或 HTTP 503 等错误时换到另一端。从 v1.7.3 起，两个地址都出现这类错误时会自动尝试同一仓库的 GitHub API。三个地址请求同一版本，均使用最初选定的文件大小和 SHA256 校验。校验不符就停止安装，不降级。更新请求不附带会话、路径、用量或设备标识。安装器未签名，SHA256 仅用于核对文件与清单是否一致。

**升级到 v1.7.7 时，由当前安装的版本负责下载。** v1.7.3 已支持自动切换到 GitHub API。若升级失败，可用 [GitHub API 手动下载并校验 v1.7.7](releases/v1.7.7.md#github-api)，再双击校验通过的安装包。

### 手动回退

安装器只接受更高版本。若提示「恢复未完成」，请先按提示核对原版本所在位置，保留现场文件。以下路径以 `%USERPROFILE%\.codex` 为起点，设置过 `CODEX_HOME` 时改用 `%CODEX_HOME%`。

1. 在 `token-usage-backups` 里找到以 `v` 和目标版本号开头的完整备份，跳过 `failed-` 开头的目录。找不到完整备份时，请保留现有安装。
2. 点「退出挂件」，把现有 `skills\token-usage` 整个移到 `skills` 之外单独保留。
3. 把旧版备份文件夹完整复制到 `skills` 下，将这份副本命名为 `token-usage`。保留原备份，避免合并不同版本的文件。
4. 双击 `skills\token-usage\widget\CodexUsageWidget.exe`，切回 Codex 核对用量。

<details><summary>查看升级提示示例</summary>

<img src="docs/img/offer.png" alt="示例中可点击一键升级" width="268">

图中版本号为演示数据。历史下载包括 [v1.7.6 一键安装版](docs/Codex-Meter-v1.7.6-win-x64.exe)、[v1.7.5 一键安装版](docs/Codex-Meter-v1.7.5-win-x64.exe)、[v1.7.4 一键安装版](docs/Codex-Meter-v1.7.4-win-x64.exe)、[v1.7.3 一键安装版](docs/Codex-Meter-v1.7.3-win-x64.exe)、[v1.7.2 一键安装版](docs/Codex-Meter-v1.7.2-win-x64.exe)、[v1.7.1 一键安装版](docs/Codex-Meter-v1.7.1-win-x64.exe)、[v1.7.0 一键安装版](docs/Codex-Meter-v1.7.0-win-x64.exe)、[v1.6.1 一键安装版](docs/Codex-Meter-v1.6.1-win-x64.exe)、[v1.6.0 一键安装版](docs/Codex-Meter-v1.6.0-win-x64.exe)、[v1.5.1 一键安装版](docs/Codex-Meter-v1.5.1-win-x64.exe)、[v1.5.0 一键安装版](docs/Codex-Meter-v1.5.0-win-x64.exe)、[v1.4.0 一键安装版](docs/Codex-Meter-v1.4.0-win-x64.exe)、[v1.3.1 一键安装版](docs/Codex-Meter-v1.3.1-win-x64.exe)、[v1.3.0 一键安装版](docs/Codex-Meter-v1.3.0-win-x64.exe)、[v1.2.0 一键安装版](docs/Codex-Meter-v1.2.0-win-x64.exe)、[v1.1.0 一键安装版](docs/Codex-Meter-v1.1.0-win-x64.exe) 和 [v1.0.0 ZIP](docs/Codex-Meter-v1.0.0-win-x64.zip)。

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

构建自动测试多种缩放下的返回操作、统计读取、中文安装路径和防覆盖。验证通过后生成 `dist\Codex-Meter-v1.7.7-win-x64.exe` 和 `dist\SHA256.txt`。完整嵌入包及其 `runtime\LICENSE.txt` 随安装器分发。可用 `setup\Verify.ps1 -Installer <安装包路径>` 重跑隔离安装测试。

## 发布后续更新

收到反馈后，在原 Issue 记录脱敏场景和处理结论。故障另记复现条件、验证版本和结果，待用户复测的项目明确标为待验证。修复发布时，在对应的[版本说明](releases/)中链接原 Issue。

1. 修改根目录 `VERSION` 为更高的三段版本号。同步更新中英文 README、安装说明、发布说明和官网静态文案中的版本及下载、校验链接。
2. 在 Windows PowerShell 运行 `.\stage-release.ps1`，也可以传入 `-RuntimeZip`。它会先构建并验证新版，然后在 `docs` 中写入带版本的 EXE、SHA256 校验文件和 [latest.json](docs/latest.json)。版本号须递增。
3. 将源代码与这三个文件在同一个提交中推送到 `main`，再将 `docs` 内容同步到 `gh-pages` 根目录。不要覆盖旧版本的 EXE。客户端从固定仓库地址读取清单，文件名由版本号生成。仅提交源代码或创建 GitHub Release 不会触发升级提示。
4. 可在发布前用 `.\setup\VerifyUpgrade.ps1` 运行回滚测试。使用 `.\setup\RunMigrationTest.ps1 -OldInstaller <旧版绝对路径> -Installer <新版绝对路径>` 验证隔离升级。两个测试只使用临时目录及模拟窗口。
5. 运行 `.\setup\VerifyClientStartup.ps1 -Installer <新版安装包路径>` 检查启动选项。加上 `-TestRegistration` 可验证任务注册、执行、禁用和同名冲突保护。该参数会短暂创建一个名称唯一的当前用户任务，运行隔离目录中的测试程序，结束后删除该任务。

## 独立工具

[Codex 本机偏好与全局指令同步](tools/codex-preference-sync/) 将长期偏好单独保存，并在对话继续时检查全局指令是否更新。需单独配置，挂件安装包和自动更新均不包含此工具。

## 致谢

用量统计的思路参考了 [tytso/codex-token-usage](https://github.com/tytso/codex-token-usage)。Windows 发行版使用独立实现的本地统计模块，不需要安装或联网拉取上游插件。随包 Python 运行时及其第三方组件的声明见安装目录中的 `runtime\LICENSE.txt`。

## 许可证

Codex Meter 的原创代码和文档采用 [MIT 许可证](LICENSE)。随包 Python 运行时和其他第三方组件仍遵循各自的许可条款。

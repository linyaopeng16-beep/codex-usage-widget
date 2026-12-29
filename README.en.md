# Codex Meter for Windows

[简体中文](README.md) · English

Track context usage, token counts, and estimated costs alongside Codex on Windows.

[Download v1.7.7 for Windows x64](https://linyaopeng16-beep.github.io/codex-usage-widget/Codex-Meter-v1.7.7-win-x64.exe) · [Backup download](releases/v1.7.7.md#github-api) · [Try it and give feedback](#try-it-and-give-feedback) · [Interactive demo](https://linyaopeng16-beep.github.io/codex-usage-widget/) · [Install](#install) · [SHA256](https://linyaopeng16-beep.github.io/codex-usage-widget/SHA256-v1.7.7.txt)

<table><tr><td align="center"><img alt="Sample conversation with 33% of the context window used" src="docs/img/session.png" width="236"></td><td align="center"><img alt="Sample local usage heatmap" src="docs/img/all.png" width="456"></td></tr></table>

The screenshots and demo use simulated data. The widget and installer use Chinese labels, shown below alongside their English meanings. This is an independent community tool with no affiliation with OpenAI.

## Try it and give feedback

1. [Install the widget](#install) and bring Codex desktop to the foreground. Open a conversation with a completed reply. In a new conversation, wait for the first response to finish.
2. Click the percentage in the bottom-right corner to pin the details. **上下文已用** shows the percentage of context **used**. The screenshot shows 33% used, so about 67% remains. A dash means the reading is unavailable.
3. Find **累计 Token** for the conversation total so far. **Token 用量** breaks it down into uncached input, cache reads, cache writes and output. If you see **最近活跃会话** (most recently active conversation), Codex Meter could not identify the current conversation confidently. The figures may belong to another one.

While Codex is in the foreground, the widget checks for a conversation change about every 250 ms. It clears the previous reading when it detects a switch. This also works for conversations created from another chat when Codex provides the exact local ID. A new conversation needs its first usage record before numbers can appear.

**[New in v1.7.7](releases/v1.7.7.md)** · Fresh installs preselect startup with the desktop app and automatic updates. Click **完成** (Finish) to save. On v1.7.6, click **检查更新** (Check for updates) → **一键升级** (Upgrade) once, then select **自动升级** (Automatic updates) and click **完成**.

**[Remaining context and quota reset times](releases/v1.7.6.md)** · Both features use existing data and require no extra requests or permissions.

- In conversation details, **上下文剩余** (Remaining context) shows the percentage and approximate number of tokens left in the context window, based on the latest valid reading and window size. This space is separate from your account quota.
- In **账号统计** (Account), the 5-hour and weekly quota cards show the next **重置** (Reset) date and time in your local time zone. Each card omits the time if Codex returns no valid timestamp. Quotas reflect the last query. Click refresh in the upper right to update them.

**Did the numbers help you decide when to switch conversations?** [Share feedback](https://github.com/linyaopeng16-beep/codex-usage-widget/issues/new?template=feedback.yml) with one situation and what helped or got in the way. If something broke, [report a bug](https://github.com/linyaopeng16-beep/codex-usage-widget/issues/new?template=bug.yml) or [check existing issues](https://github.com/linyaopeng16-beep/codex-usage-widget/issues).

GitHub issues are public. Leave out chat content, raw logs, API keys and credentials. Screenshots are optional. Hide account details, file paths and conversation titles before attaching one.

## Install

You need Windows 10 or 11 (x64), .NET Framework 4.8 and the Codex desktop app. The installer bundles Python 3.14.11. You do not need a separate Python or Node.js installation.

1. Download [Codex-Meter-v1.7.7-win-x64.exe](https://linyaopeng16-beep.github.io/codex-usage-widget/Codex-Meter-v1.7.7-win-x64.exe). The installer is unsigned. Follow your device's security policy. Open PowerShell in the download folder and run the command below. Compare the result with the first 64 characters of the [published checksum](https://linyaopeng16-beep.github.io/codex-usage-widget/SHA256-v1.7.7.txt). A match verifies file consistency only. Stop if the values differ.

   ```powershell
   (Get-FileHash -Algorithm SHA256 .\Codex-Meter-v1.7.7-win-x64.exe).Hash.ToLowerInvariant()
   ```

2. Double-click the EXE as your usual Windows user. The widget starts immediately. Review the startup and update options and click **完成** (Finish) to save.
3. Switch back to Codex. Hover over the badge to preview, click to pin, then click the badge again or click outside to dismiss. The widget hides when another app is in front.

The default Codex home is `%USERPROFILE%\.codex`. If you set `CODEX_HOME`, use that folder instead. The installer needs a local folder without directory links. It installs the widget and the `$token-usage` skill under `skills\token-usage` in that home. To reopen the widget, run `widget\CodexUsageWidget.exe` inside the installation folder. You can also request a local usage snapshot by typing `$token-usage` in a new Codex conversation.

### Startup and automatic updates

**Fresh installs** · The installer preselects **随 ChatGPT / Codex 启动** (Start with ChatGPT or Codex) and **自动升级** (Automatic updates). You can clear either box. **随 Windows 登录启动** (Start at Windows sign-in) remains a separate opt-in. Click **完成** (Finish) to save. Only one widget runs per Windows session.

**Upgrades and settings** · Upgrades preserve your startup choices. When upgrading from v1.7.6 or earlier, automatic updates are off unless you select **自动升级** and click **完成**. To change either option later, reopen the matching installer for your current version, adjust the settings and click **完成**. No reinstallation is needed.

With automatic updates enabled, a scheduled check downloads a newer installer only if the GitHub Pages and GitHub Raw manifests agree on the version, size and SHA256. The installer remains unsigned. The widget verifies the file size and SHA256, then the installer runs an offline check, backs up the old folder and restarts the widget. The desktop app stays open. After a failed automatic update rolls back, the widget skips automatic retries for that version. If only one manifest is valid or the two disagree, you can still upgrade manually. Clicking **检查更新** only shows the result.

Windows Task Scheduler starts the widget for the current user when the Windows desktop package reports a launch event for `OpenAI.Codex_2p2nqsd0c76g0!App`. No extra background process is needed. Switching chats, restoring a tray window or opening a browser tab may not trigger the task. If the app does not emit a matching event or Windows blocks task creation, use sign-in startup or launch the widget manually.

To disable startup with the desktop app, find `Codex Meter - Start with Codex` in Task Scheduler. Confirm that the action points to this installation's `widget\CodexUsageWidget.exe` before disabling it. Leave unrelated tasks with the same name untouched.

## Read the numbers

- **上下文压缩记录** (context compactions) appears when Codex records compaction events for the identified conversation. Use the arrows or mouse wheel to compare readings before and after each event. Compaction can free context space while the cumulative token count keeps growing.
- Click **用量与热力图** (Usage and heatmap) at the bottom. In **本机统计** (Local), choose **会话** (Conversations) to sort by time, tokens or estimated cost. The periods are **全部** (All), **30 天** and **7 天**. Select **含后台任务** to include background work. Click **返回明细** to return to the pinned conversation.
- **费用（估算）** is an API-equivalent estimate in CNY. Version 1.7.7 uses a [local price snapshot](package/token-usage/scripts/rates.json) dated 2026-12-25 and a fixed rate of CNY 6.7004 per USD. Missing cache-write prices default to 1.25 times the input price. **未计价** means no price is available, and a trailing `+` means the estimate covers only the priced portion. Use your bill for actual charges and the account view for any reported quota.

## Data and network access

- **Local usage works offline.** The widget reads local Codex navigation logs, the thread index and usage records, including Zstandard archives. It needs no API key. Missing records and changes to the log format can leave gaps. By default it caches aggregate figures, dates and model names in `%LOCALAPPDATA%\CodexUsageWidget\history-v1.json`. Conversation titles and IDs stay out of that cache.
- **Account usage is optional.** Selecting **账号统计** (Account) uses your signed-in Codex CLI to query usage online via `account/usage/read` and, when available, quotas via `account/rateLimits/read`. The widget keeps account results in memory only. Account data can lag or use different day boundaries. Keep local and account totals separate.
- **Account cost estimates** multiply account tokens by the average cost per priced token on this computer for the selected period. Hover over a day to see its estimate. Both the account total and daily estimates round to the nearest whole yuan. Local conversation costs keep their existing precision. **All** uses the lifetime total when available, otherwise only reported days in the 26-week grid. The 7-day and 30-day views also count only reported days. For positive usage, **未计价** indicates that no reliable local rate is available. Reported zero usage shows ¥0. Model and cache usage can differ across devices. Check your bill for actual charges.
- **Update checks use the network independently of the account view.** With Codex in front, the widget checks about 10 seconds after startup and then every six hours. Version 1.7.7 requests version manifests from GitHub Pages and GitHub Raw, choosing the newest valid version and preferring Pages on a tie. It sends no conversations, paths, usage totals or device IDs with these requests. With automatic updates off, downloads require a click on **一键升级**.

For the installer, v1.7.7 tries the selected feed's host first, then the other host on a network or HTTP error. If both requests fail that way, it automatically tries the same repository's GitHub API. All three requests target the same version. A size or SHA256 mismatch stops installation. The API is only a download fallback. If neither manifest is valid, the update check stops.

**Your installed version downloads the update.** The [v1.7.3 installer](releases/v1.7.3.md) includes automatic GitHub API fallback. If the upgrade fails, [download and verify v1.7.7 manually via the GitHub API](releases/v1.7.7.md#github-api), then open the verified installer.

## Upgrade or roll back

From v1.2.0 onward, click **检查更新** (Check for updates) or watch for a blue dot on the badge. Click **一键升级** (Upgrade) to download the newer version. The widget checks the size and SHA256. For v1.0.0 and v1.1.0, download the current EXE manually, run it and click **一键升级**.

The installer checks the new version offline before stopping the old one. It backs up the previous folder under `token-usage-backups` in your Codex home and preserves the sign-in shortcut and usage cache. If startup fails, it tries to restore the previous folder and restart a previously running widget. If it reports **恢复未完成** (recovery incomplete), locate the original files at the path shown before moving anything.

**Manual rollback after an upgrade** requires a complete backup. The installer refuses to overwrite a newer or identical version.

1. In `token-usage-backups`, locate the folder starting with the old version number (prefixed with `v`). Skip folders starting with `failed-`. If no complete backup is available, keep the current installation in place.
2. Click **退出挂件** (Quit). Move the current `skills\token-usage` folder somewhere safe outside `skills`. Keep it separate from the backup.
3. Copy the entire old backup folder into `skills` and rename the copy to `token-usage`. Keep the original backup intact. Run `skills\token-usage\widget\CodexUsageWidget.exe` and check the badge in Codex.

To uninstall, quit the widget. If you enabled startup with the desktop app, remove only the verified widget task described above. Open `shell:startup` in File Explorer and remove only its `CodexUsageWidget.lnk` shortcut if present. Move the installation folder out of `skills`. The aggregate cache can be removed separately.

## Further reading

[Installation guide in Chinese](package/INSTALL.md) · [Release notes](releases/v1.7.7.md) · [Previous version (v1.7.6)](releases/v1.7.6.md) · [v1.7.5](releases/v1.7.5.md) · [Build instructions in Chinese](README.md#从源代码构建)

The usage tracking approach was inspired by [tytso/codex-token-usage](https://github.com/tytso/codex-token-usage). The Windows widget uses its own local reader. The bundled Python runtime includes its own terms and third-party notices in `runtime\LICENSE.txt`.

## License

Codex Meter's original code and documentation are licensed under the [MIT License](LICENSE). The bundled Python runtime and other third-party components retain their own licenses.

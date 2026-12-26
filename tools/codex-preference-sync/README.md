# Codex 本机偏好与全局指令同步

适用于 Windows、Python 3.12 或更高版本，以及支持本地命令 Hook 的 Codex。仅使用 Python 标准库。可独立使用，无需安装用量挂件。

- **长期偏好**单独保存在 `ld_preferences.md`。新记录不会增加 `AGENTS.md` 的长度。可按项目和章节读取。
- **全局指令**在主对话提交新消息时检查。对话已读取当前版本时，Hook 不追加提醒。版本尚未核实时，Hook 提示按需读取，并在普通模式附一条简短的防重复确认提醒。必要审批仍然保留。
- **同步范围**限同一台电脑、同一个 Codex 用户目录。不会向其他会话发消息，也不会重启正在执行的任务。没有跨设备传输、项目交接、聊天备份或账号同步功能。

## 1. 安装偏好工具

以下步骤使用默认目录 `$HOME\.codex`。先检查脚本并备份已有配置。若已有同名脚本、偏好文件、`AGENTS.override.md` 或旧版同步工具，请先核对差异，避免覆盖和重复注册。

在**本目录**打开 PowerShell。下列命令只复制脚本和空白模板，不改动已有的全局指令和 Hook 配置。

```powershell
$root = Join-Path $HOME '.codex'
$scripts = 'ld_memory_sync.py', 'ld_rule_sync.py', 'ld_preferences_hook.py'
foreach ($name in ($scripts + 'ld_preferences.md' + 'AGENTS.override.md')) {
    if (Test-Path -LiteralPath (Join-Path $root $name)) { throw "已存在 $name，请先核对" }
}
[void][IO.Directory]::CreateDirectory((Join-Path $root 'memories_v2/extensions/ad_hoc/notes'))
foreach ($name in $scripts) {
    [IO.File]::Copy((Resolve-Path -LiteralPath $name).Path, (Join-Path $root $name))
}
[IO.File]::Copy((Resolve-Path -LiteralPath 'ld_preferences.example.md').Path, (Join-Path $root 'ld_preferences.md'))
```

将 [AGENTS.example.md](AGENTS.example.md) 的内容按需合并到 `$HOME\.codex\AGENTS.md`，保留原有指令及 `ld_preferences.md` 读取入口。如该文件不存在，可直接将示例复制到这个位置。偏好工具遇到全局覆盖文件 `AGENTS.override.md` 会停止，避免读取入口与实际加载的指令不一致。

运行以下命令，首次使用空白模板应返回 `"synced": true` 和 `"revision": 0`。

```powershell
$tool = Join-Path $HOME '.codex/ld_memory_sync.py'
python -I -B -X utf8 $tool list
```

## 2. 让已打开的对话检查更新

这一步可选。用下面的命令根据本机路径**打印** [Hook 配置示例](hooks.example.json)，再检查输出。

```powershell
$exe = python -I -B -X utf8 -c "import sys; print(sys.executable)"
$hook = Join-Path $HOME '.codex/ld_preferences_hook.py'
$config = Get-Content -LiteralPath 'hooks.example.json' -Raw -Encoding UTF8 | ConvertFrom-Json
$item = $config.hooks.UserPromptSubmit[0].hooks[0]
$item.command = $item.command.Replace('__PYTHON_EXE__', $exe.Replace('\','/')).Replace('__HOOK_PATH__', $hook.Replace('\','/'))
$config | ConvertTo-Json -Depth 8
```

将输出合并到 `$HOME\.codex\hooks.json`。若已有 `hooks.UserPromptSubmit`，只追加对应数组项一次，保留其他 Hook。按 [Codex 官方 Hook 说明](https://learn.chatgpt.com/docs/hooks#review-and-trust-hooks) 在设置或 CLI 的 `/hooks` 中审查并信任该命令。停用时移除这一个配置项即可。安装和更新挂件不会自动执行这些步骤。

## 3. 使用与排查

可在偏好文件的六个标题下填写基础偏好，保留标题和数据边界。边界内的内容由脚本维护。下面的尖括号内容需要替换，只有确实想保存或撤销记录时才运行相应命令。

```powershell
$tool = Join-Path $HOME '.codex/ld_memory_sync.py'
python -I -B -X utf8 $tool list --scope "通用" --section "协作与交付"
python -I -B -X utf8 $tool set "<主题>" "<内容>" --scope "<项目名>"
python -I -B -X utf8 $tool forget "<主题>" --scope "<项目名>"
```

- 省略写入范围时使用「通用」。同一范围、同一主题以最后一条为准。`forget` 追加撤销记录，会保留旧笔记。已持有完整记录时可用 `list --since N` 检查版本，版本号只跟踪笔记。手工修改的基础章节需要用 `--section` 重新读取。
- 如果 `synced` 为 `false`，先核对偏好文件、原始笔记和备份。确认笔记完整后，运行 `python -I -B -X utf8 $tool sync` 重建当前记录区。不要反复执行 `set`。
- Hook 根据全局指令内容和会话标识的摘要缓存核对结果。未确认时，最多检查当前会话日志末尾 1 MiB。缺少日志路径时会尝试只读查询本机 `state_5.sqlite` 的当前会话记录。日志格式改变、上下文缺失或无法读取时，可能重复提醒。收到提醒不代表模型已执行读取。
- Hook 跳过子代理、空输入和超过 256000 字节的输入。计划模式不写核对结果。脚本不联网，不保存用户消息。主动读取的指令或偏好会进入当次对话上下文。

个人文件、`memories_v2/extensions/ad_hoc/notes/ldsync-*.md`、`ld_rule_refresh/` 和锁文件应留在本机。请勿将自己的配置、笔记、密钥或日志提交到仓库。

#requires -Version 5.1
[CmdletBinding()]
param(
    [switch] $CheckOnly,
    [string] $Destination,
    [switch] $NoStart,
    [switch] $NoStartup,
    [switch] $Startup,
    [switch] $AskStartup
)

$ErrorActionPreference = 'Stop'

function Get-ExecutablePaths([string[]] $Names) {
    Get-Command -Name $Names -CommandType Application -All -ErrorAction SilentlyContinue |
        ForEach-Object { $_.Source }
}

function Find-MeterPython {
    $paths = @(Get-ExecutablePaths @('python.exe','python3.exe'))
    foreach ($launcher in @(Get-ExecutablePaths @('py.exe'))) {
        try {
            # List existing installations only. Never request a new interpreter.
            foreach ($line in @(& $launcher -0p 2>$null)) {
                if ($line -match '(?i)([A-Z]:\\.*\\python(?:[0-9.]*t?)?\.exe)\s*$') {
                    $paths += $Matches[1]
                }
            }
        } catch { continue }
    }
    foreach ($dir in @("$env:LOCALAPPDATA\Programs\Python", $env:ProgramFiles, "$env:SystemDrive\")) {
        if (!$dir) { continue }
        foreach ($folder in (Get-ChildItem -LiteralPath $dir -Directory -Filter 'Python3*' -ErrorAction SilentlyContinue)) {
            $paths += [IO.Path]::Combine($folder.FullName, 'python.exe')
        }
    }
    $paths += "$HOME\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe"
    $probe = 'import sys,json,sqlite3; sys.exit(1) if sys.version_info < (3,11) else print(json.dumps([sys.executable,sys.version.split()[0]]))'
    foreach ($exe in ($paths | Select-Object -Unique)) {
        if (!$exe -or $exe -like '*\Microsoft\WindowsApps\*' -or ![IO.File]::Exists($exe)) { continue }
        try {
            $result = & $exe -I -B -X utf8 -c $probe 2>$null
            if ($LASTEXITCODE -ne 0 -or !$result) { continue }
            $details = $result | ConvertFrom-Json
            if ([IO.Path]::IsPathRooted($details[0]) -and [IO.File]::Exists($details[0])) {
                Write-Host "Python $($details[1])  $($details[0])"
                return $details[0]
            }
        } catch { continue }
    }
    throw '找不到带 sqlite3 的 Python 3.11 或更高版本。请安装 Python 后重试。'
}

function Find-MeterNode {
    $paths = @(Get-ExecutablePaths @('node.exe'))
    $paths += @("$env:ProgramFiles\nodejs\node.exe", "$env:LOCALAPPDATA\Programs\nodejs\node.exe",
                "$HOME\.cache\codex-runtimes\codex-primary-runtime\dependencies\node\bin\node.exe")
    $probe = "if(typeof require('node:zlib').createZstdDecompress !== 'function')process.exit(1); console.log(process.versions.node)"
    foreach ($exe in ($paths | Select-Object -Unique)) {
        if (!$exe -or ![IO.File]::Exists($exe)) { continue }
        try {
            $version = & $exe -e $probe 2>$null
            if ($LASTEXITCODE -eq 0 -and $version) {
                Write-Host "Node.js $version  $exe"
                return [IO.Path]::GetFullPath($exe)
            }
        } catch { continue }
    }
    throw '未找到具备 node:zlib.createZstdDecompress 的 Node.js。建议安装 Node.js 24 或更高版本后重试。'
}

function Get-PackageFiles([string] $Folder) {
    foreach ($entry in (Get-ChildItem -LiteralPath $Folder -Force)) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "安装包包含不支持的链接 $($entry.Name)" }
        if ($entry.Name -in '__pycache__','runtime.json' -or $entry.Extension -in '.pyc','.pyo') { continue }
        if ($entry.PSIsContainer) { Get-PackageFiles $entry.FullName } else { $entry }
    }
}

try {
    if ($Startup -and $NoStartup) { throw '请不要同时指定 -Startup 与 -NoStartup。' }
    if (![Environment]::Is64BitOperatingSystem -or
        ![IO.File]::Exists("$env:windir\Microsoft.NET\Framework64\v4.0.30319\clr.dll")) {
        throw '需要 64 位 Windows 10/11 和 .NET Framework 4.x。'
    }

    # Expand a short DOS path (e.g. TEMP) just as Get-ChildItem does for children.
    $source = (Get-Item -LiteralPath (Join-Path $PSScriptRoot 'token-usage') -Force).FullName
    if ([string]::IsNullOrWhiteSpace($Destination)) {
        $codexHome = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $HOME '.codex' }
        $Destination = Join-Path $codexHome 'skills\token-usage'
    }
    $resolved = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
    $target = [IO.Path]::GetFullPath($resolved).TrimEnd('\')
    if (!$target -or $target -eq $source -or $target.StartsWith($source + '\',[StringComparison]::OrdinalIgnoreCase)) {
        throw '安装目标必须在发布包的 token-usage 文件夹之外。'
    }
    Write-Host "安装目标  $target"
    $exists = Test-Path -LiteralPath $target
    if ($exists) {
        Write-Host '目标已存在。正式安装将安全退出，请先备份并移走旧版本。' -ForegroundColor Yellow
        if (!$CheckOnly) { exit 2 }
    }
    $required = @('SKILL.md','agents\openai.yaml','scripts\dashboard.py','scripts\usage_core.py',
                  'scripts\rates.json','scripts\rollouts.cjs','ui\panel.html','widget\CodexUsageWidget.exe',
                  'widget\meter_server.py','widget\meter_data.py','widget\meter_route.py','widget\history.py')
    foreach ($name in $required) {
        if (![IO.File]::Exists((Join-Path $source $name))) { throw "缺少文件 token-usage\$name，请先完整解压安装包。" }
    }
    $files = @(Get-PackageFiles $source)
    foreach ($file in $files) {
        if (!$file.FullName.StartsWith($source + '\',[StringComparison]::OrdinalIgnoreCase)) {
            throw '安装包的文件路径无法正确解析，请解压至本机的普通文件夹。'
        }
    }
    $python = Find-MeterPython
    $node = Find-MeterNode
    if ($CheckOnly) {
        Write-Host '程序文件和运行环境检查通过。未写入文件，未启动挂件。'
        exit 0
    }
    $enableStartup = $Startup.IsPresent
    if ($AskStartup -and !$NoStartup -and !$Startup) {
        $answer = Read-Host '是否让挂件随当前 Windows 用户登录而启动？输入 Y 开启，直接回车跳过'
        $enableStartup = $answer.Trim() -in 'y','yes'
    }

    # The destination must be new. File.Copy(...,false) also refuses to overwrite.
    $parent = [IO.Path]::GetDirectoryName($target)
    [void][IO.Directory]::CreateDirectory($parent)
    [void](New-Item -ItemType Directory -Path $target -ErrorAction Stop)
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($source.Length + 1)
        $outPath = [IO.Path]::Combine($target, $relative)
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($outPath))
        [IO.File]::Copy($file.FullName, $outPath, $false)
    }
    $widget = [IO.Path]::Combine($target,'widget')
    $executable = [IO.Path]::Combine($widget,'CodexUsageWidget.exe')
    $runtime = [ordered]@{ python = $python; node = $node } | ConvertTo-Json -Compress
    $bytes = [Text.Encoding]::UTF8.GetBytes($runtime)
    $stream = [IO.File]::Open([IO.Path]::Combine($widget,'runtime.json'),[IO.FileMode]::CreateNew)
    try { $stream.Write($bytes,0,$bytes.Length) } finally { $stream.Dispose() }
    Write-Host '已安装 Codex 用量挂件和 token-usage 技能。' -ForegroundColor Green
    if ($enableStartup) {
        try {
            $startupDir = [Environment]::GetFolderPath('Startup')
            if (!$startupDir) { throw '找不到当前用户的启动文件夹。' }
            $path = Join-Path $startupDir 'CodexUsageWidget.lnk'
            if (Test-Path -LiteralPath $path) { throw '已有同名快捷方式，保留原文件。' }
            $shell = New-Object -ComObject WScript.Shell
            $link = $shell.CreateShortcut($path)
            $link.TargetPath = $executable
            $link.WorkingDirectory = $widget
            $link.Save()
            Write-Host '已启用当前用户登录启动。'
        } catch { Write-Warning "未设置登录启动。$($_.Exception.Message)" }
    }
    if (!$NoStart) {
        Start-Process -FilePath $executable -WorkingDirectory $widget -WindowStyle Hidden
        Write-Host '已请求启动。请切换到 Codex 桌面版，查看窗口右下角。'
    }
    Write-Host '在 Codex 新对话中输入 $token-usage 可查看看板。'
    exit 0
} catch {
    Write-Host "安装未完成。$($_.Exception.Message)" -ForegroundColor Red
    exit 1
}

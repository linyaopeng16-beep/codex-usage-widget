param([Parameter(Mandatory=$true)][string]$Installer)
$ErrorActionPreference = 'Stop'
$installer = (Resolve-Path -LiteralPath $Installer).Path
$src = Join-Path (Split-Path -Parent $PSScriptRoot) 'package\token-usage'
$work = Join-Path ([IO.Path]::GetTempPath()) ('codex-check-' + [Guid]::NewGuid().ToString('N'))
$target = Join-Path $work '安装 测试\token-usage'
$old = @{}
foreach ($key in 'PATH','CODEX_HOME','CODEX_THREAD_ID','LOCALAPPDATA') { $old[$key] = [Environment]::GetEnvironmentVariable($key) }
try {
    # Isolate this test process and its children from any system Python, Node and user logs.
    $env:PATH = "$env:WINDIR\System32;$env:WINDIR"
    $env:CODEX_HOME = Join-Path $work 'fixture'
    $env:LOCALAPPDATA = Join-Path $work 'local'
    $env:CODEX_THREAD_ID = '00000000-0000-4000-8000-000000000001'
    [void][IO.Directory]::CreateDirectory($env:CODEX_HOME)
    [void][IO.Directory]::CreateDirectory($env:LOCALAPPDATA)
    foreach ($expected in 0,2) {
        $proc = Start-Process -FilePath $installer -ArgumentList @('--test-install',('"'+$target+'"')) -WindowStyle Hidden -Wait -PassThru
        if ($proc.ExitCode -ne $expected) { throw "Installer returned $($proc.ExitCode), expected $expected" }
    }
    foreach ($item in 'LICENSE','runtime\LICENSE.txt','widget\CodexUsageWidget.exe','agents\openai.yaml','INSTALL.md') {
        if (!(Test-Path -LiteralPath (Join-Path $target $item) -PathType Leaf)) { throw "Missing $item" }
    }
    $self = Start-Process -FilePath (Join-Path $target 'widget\CodexUsageWidget.exe') -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
    if ($self.ExitCode -ne 0) { throw 'Installed runtime self-test failed' }
    $installedVersion = [IO.File]::ReadAllText((Join-Path $target 'VERSION')).Trim()
    $wantedVersion = [IO.File]::ReadAllText((Join-Path (Split-Path -Parent $PSScriptRoot) 'VERSION')).Trim()
    if ($installedVersion -ne $wantedVersion) { throw 'Packaged version mismatch' }
    $python = Join-Path $target 'runtime\python.exe'
    $opt = @('-I','-B','-X','utf8')
    foreach ($suite in 'scripts','widget') {
        & $python @opt -m unittest discover -s (Join-Path $src $suite) -p 'test_*.py'
        if ($LASTEXITCODE) { throw "Failed $suite tests" }
    }
    $seed = @"
from compression import zstd
import sys, sqlite3, os
from pathlib import Path
sys.path.insert(0, sys.argv[1])
from test_rollout_reader import fixture, THREAD
dest = Path(os.environ['CODEX_HOME']) / 'sessions' / '2026' / '01' / '02'
dest.mkdir(parents=True)
(dest / ('rollout-2026-01-02T00-00-00-' + THREAD + '.jsonl.zst')).write_bytes(zstd.compress(fixture()))
db = sqlite3.connect(Path(os.environ['CODEX_HOME']) / 'state_5.sqlite')
db.execute('CREATE TABLE threads(id, rollout_path, name, title, thread_source, originator, model, archived, updated_at_ms)')
db.execute('INSERT INTO threads VALUES (?,?,?,?,?,?,?,?,?)', (THREAD, str(next(dest.glob('*.zst'))), 'Demo session', '', 'user', 'Codex Desktop', 'gpt-6.3-astra', 0, 1))
db.commit()
db.close()
"@
    & $python @opt -c $seed (Join-Path $src 'scripts')
    if ($LASTEXITCODE) { throw 'Unable to write test fixture' }
    $out = Join-Path $work 'snapshot.html'
    $summary = & $python @opt (Join-Path $target 'scripts\dashboard.py') --period all --output $out
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $out)) { throw 'Snapshot failed' }
    $report = $summary | ConvertFrom-Json
    if ($report.period.tokens -ne 130 -or $report.current.used -ne 130) { throw 'Snapshot totals' }
    $hist = 'refresh' | & $python @opt (Join-Path $target 'widget\history.py')
    if ($LASTEXITCODE) { throw 'History reader failed' }
    $report = $hist | ConvertFrom-Json
    if (!$report.ok -or $report.errors -or $report.periods.all.tokens -ne 130) { throw 'History totals' }
    $pages = @('refresh all recent user 0', 'list all cost all 0', 'refresh') | & $python @opt (Join-Path $target 'widget\history.py')
    if ($LASTEXITCODE -or $pages.Count -ne 3) { throw 'Session list IPC failed' }
    foreach ($index in 0,1) {
        $page = ($pages[$index] | ConvertFrom-Json).listing
        if ($page.total -ne 1 -or $page.rows[0].threadId -ne $env:CODEX_THREAD_ID -or $page.rows[0].title -ne 'Demo session' -or $page.rows[0].tokens -ne 130 -or
            $page.rows[0].cost -le 0 -or $page.rows[0].cost -ne $report.periods.all.cost) { throw 'Session list amounts' }
    }
    if ($pages[2] -match 'listing|threadId|Demo session') { throw 'Summary contained private session metadata' }
    Write-Output 'Session title, sort, cost and separate summary OK'
    $now = '12345' | & $python @opt (Join-Path $target 'widget\meter_server.py')
    if ($LASTEXITCODE -or !$now) { throw 'Session reader failed' }
    $report = $now | ConvertFrom-Json
    if (!$report.ok -or $report.tokens -ne 130 -or $report.read -ne 60 -or $report.output -ne 30) { throw 'Session totals' }
    Write-Output 'Embedded runtime, Unicode paths, no-overwrite, session, history and HTML snapshot OK'
    Write-Output "Verified location $target"
} finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key]) }
}

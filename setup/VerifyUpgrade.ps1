# Windows PowerShell 5.1. Run beside Setup.cs. Only synthetic installations are used.
[CmdletBinding()]
param([string]$WorkRoot = [IO.Path]::GetTempPath())
$ErrorActionPreference = 'Stop'
$work = Join-Path ([IO.Path]::GetFullPath($WorkRoot)) ('upgrade 验证 ' + [guid]::NewGuid().ToString('N').Substring(0,12))
[void](New-Item -ItemType Directory -Path $work)
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$payload = Join-Path $work 'payload'
$exe = 'widget\CodexUsageWidget.exe'
$setup = Join-Path $work 'Setup.exe'
$encoding = [Text.UTF8Encoding]::new($true)
function Write-FixtureFile([string]$Name,[string]$Text) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Name))
    [IO.File]::WriteAllText($Name,$Text,$encoding)
}
function Assert-Upgrade([bool]$Ok,[string]$Why) {
    if (!$Ok) { throw "$Why ($work)" }
}
function Start-Fixture([string]$Path,[string]$Arguments,[string]$Site) {
    $info = [Diagnostics.ProcessStartInfo]::new($Path,$Arguments)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.WorkingDirectory = $work
    $info.EnvironmentVariables['CODEX_HOME'] = $Site
    return [Diagnostics.Process]::Start($info)
}
function Assert-Update([string]$Site,[int]$ProcessId,[int]$Expected,[string]$Mode='--update') {
    $p = Start-Fixture $setup "$Mode $ProcessId" $Site
    Assert-Upgrade ($p.WaitForExit(30000)) 'Installer timeout'
    Assert-Upgrade ($p.ExitCode -eq $Expected) "Expected $Expected, got $($p.ExitCode)"
}
# One invisible, titled NativeWindow per fake widget. All children time out on their own.
Write-FixtureFile "$work\Mock.cs" @'
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
class Mock : NativeWindow {
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x10) { Application.ExitThread(); return; }
        base.WndProc(ref m);
    }
    [STAThread]
    static int Main(string[] args) {
        string home=Environment.GetEnvironmentVariable("CODEX_HOME");
        if(String.IsNullOrEmpty(home) || !File.Exists(Path.Combine(home,"fixture"))) return 99;
        if(args.Length==1 && args[0]=="--self-test")
            return File.Exists(Path.Combine(home,"bad-preflight")) ? 15 : 0;
        string version=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\VERSION");
        if(File.Exists(version) && File.ReadAllText(version).Trim()=="1.2.0" &&
            File.Exists(Path.Combine(home,"fail-new"))) return 14;
        Mock window=new Mock();
        window.CreateHandle(new CreateParams { Caption="Codex 用量挂件",Style=unchecked((int)0x80000000),Width=1,Height=1 });
        var clock=Stopwatch.StartNew();
        var timer=new Timer { Interval=100 };
        timer.Tick+=delegate { if(clock.ElapsedMilliseconds>60000 || File.Exists(Path.Combine(home,"stop")))
                                 Application.ExitThread(); };
        timer.Start();
        File.WriteAllText(Path.Combine(home,"running.pid"),Process.GetCurrentProcess().Id.ToString());
        Application.Run();
        GC.KeepAlive(window);
        GC.KeepAlive(timer);
        return 0;
    }
}
'@
foreach ($part in 'runtime\python.exe','scripts\usage_core.py','scripts\dashboard.py','scripts\rollout_reader.py',
         'scripts\rates.json','widget\meter_server.py','widget\meter_route.py','widget\meter_data.py','widget\history.py','ui\panel.html') {
    Write-FixtureFile "$payload\$part" 'fixture'
}
Write-FixtureFile "$payload\SKILL.md" "---`nname: token-usage`n---`n"
Write-FixtureFile "$payload\VERSION" '1.2.0'
& $compiler /nologo /target:winexe /platform:x64 /r:System.Windows.Forms.dll "/out:$payload\$exe" "$work\Mock.cs"
Assert-Upgrade ($LASTEXITCODE -eq 0) 'Mock compilation failed'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $work 'payload.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($payload,$zip)
& $compiler /nologo /target:winexe /platform:x64 /codepage:65001 /define:SETUP_TEST /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll "/resource:$zip,package.zip" "/out:$setup" "$PSScriptRoot\Setup.cs" "$PSScriptRoot\AutoUpdateSettings.cs"
Assert-Upgrade ($LASTEXITCODE -eq 0) 'Setup compilation failed'

function New-Fixture([string]$Name,[string]$Version) {
    $site = Join-Path $work $Name
    $target = Join-Path $site 'skills\token-usage'
    Write-FixtureFile "$site\fixture" 'test'
    Write-FixtureFile "$target\old-only" 'user changes'
    Get-ChildItem -LiteralPath $payload | ForEach-Object {
        if ($_.Name -ne 'VERSION') { Copy-Item -LiteralPath $_.FullName -Destination $target -Recurse }
    }
    if ($Version) { Write-FixtureFile "$target\VERSION" $Version }
    return $site
}
function Start-Old([string]$Site) {
    $p = Start-Fixture "$Site\skills\token-usage\$exe" '' $Site
    for ($i=0; $i -lt 80 -and !(Test-Path -LiteralPath "$Site\running.pid"); $i++) { Start-Sleep -Milliseconds 50 }
    Assert-Upgrade (!$p.HasExited -and (Test-Path -LiteralPath "$Site\running.pid")) 'Mock failed to start'
    return $p
}
$control = New-Fixture 'control' ''
$bad = New-Fixture 'invalid-package' '1.1.0'
$fail = New-Fixture 'failed-launch' ''
$auto = New-Fixture 'automatic' '1.1.0'
try {
    $other = Start-Old $control
    foreach ($v in '1.2.0','1.10.0','invalid') {
        $site = New-Fixture $v $v
        Assert-Update $site $other.Id 2
        Assert-Upgrade ([IO.File]::ReadAllText("$site\skills\token-usage\VERSION") -eq $v) 'Existing version changed'
    }
    $unknown = New-Fixture 'unknown' ''
    Write-FixtureFile "$unknown\skills\token-usage\SKILL.md" "---`nname: other`n---`n"
    Assert-Update $unknown $other.Id 2
    Assert-Update $fail $other.Id 7
    Assert-Upgrade (!(Test-Path -LiteralPath "$fail\token-usage-backups")) 'PID rejection created backups'
    Write-FixtureFile "$bad\bad-preflight" '1'
    $v10 = New-Fixture 'legacy10' ''
    $folder = Join-Path $v10 'skills\token-usage'
    [IO.Directory]::Move((Join-Path $folder 'runtime'),(Join-Path $v10 'unrelated-runtime'))
    [IO.File]::Move((Join-Path $folder 'scripts\rollout_reader.py'),(Join-Path $folder 'scripts\rollouts.cjs'))
    Write-FixtureFile "$folder\widget\runtime.json" '{}'
    Assert-Update $v10 $other.Id 7
    $old = Start-Old $bad
    Assert-Update $bad $old.Id 4
    Assert-Upgrade (!$old.HasExited -and (Test-Path -LiteralPath "$bad\skills\token-usage\old-only")) 'Preflight disturbed old widget'
    Write-FixtureFile "$fail\fail-new" '1'
    $legacy = Start-Old $fail
    $failedSetting = Join-Path $fail 'skills\token-usage\auto-update.enabled'
    Write-FixtureFile $failedSetting 'on:1.2.0'
    Assert-Update $fail $legacy.Id 8 '--auto-update'
    Assert-Upgrade ([IO.File]::ReadAllText($failedSetting) -ceq 'on:1.2.0') 'Rollback did not retain the attempted version'
    Assert-Upgrade ($legacy.HasExited -and [int][IO.File]::ReadAllText("$fail\running.pid") -ne $legacy.Id) 'No restart after rollback'
    Assert-Upgrade (!(Test-Path -LiteralPath "$fail\skills\token-usage\VERSION")) 'Legacy version not restored'
    Assert-Upgrade ([IO.File]::ReadAllText("$fail\skills\token-usage\old-only") -eq 'user changes') 'Lost original content'
    Assert-Upgrade (@(Get-ChildItem -LiteralPath "$fail\token-usage-backups" -Filter 'failed-v1.2.0-*' -Directory).Count -eq 1) 'Failed package not retained'
    Assert-Upgrade (!$other.HasExited -and !$old.HasExited) 'Wrong widget was closed'
    $before = Start-Old $auto
    $setting = Join-Path $auto 'skills\token-usage\auto-update.enabled'
    Assert-Update $auto $before.Id 6 '--auto-update'
    Write-FixtureFile $setting 'on:1.1.9'
    Assert-Update $auto $before.Id 6 '--auto-update'
    Assert-Upgrade (!$before.HasExited) 'Unapproved automatic version closed the widget'
    Write-FixtureFile $setting 'on:1.2.0'
    Assert-Update $auto $before.Id 0 '--auto-update'
    Assert-Upgrade ($before.HasExited -and [int][IO.File]::ReadAllText("$auto\running.pid") -ne $before.Id) 'No restart after automatic upgrade'
    Assert-Upgrade ([IO.File]::ReadAllText($setting) -ceq 'on') 'Automatic update preference lost'
    Assert-Upgrade ([IO.File]::ReadAllText("$auto\skills\token-usage\VERSION") -eq '1.2.0') 'New version missing'
    Write-Output 'PASS: automatic upgrade requires the requested version, preserves preference and restarts'
    Write-Output 'PASS: version rules, unknown folder, PID/path matching, preflight failure, rollback and restart'
} finally {
    foreach ($site in $control,$bad,$fail,$auto) { Write-FixtureFile "$site\stop" '1' }
}


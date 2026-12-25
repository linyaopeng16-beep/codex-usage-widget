#requires -Version 5.1
# Use a dedicated offline *.test.exe only. Its widget must isolate all named
# objects and write preflight.ok (test GUID) and started.pid under CODEX_HOME.
param([Parameter(Mandatory)][string]$OldInstaller, [Parameter(Mandatory)][string]$Installer)
$ErrorActionPreference = 'Stop'
foreach ($file in $OldInstaller,$Installer) {
    if ($file -notmatch '^[A-Za-z]:[\\/].+\.exe$' -or ![IO.File]::Exists($file)) { throw 'Expected an absolute local installer path.' }
}
if ($Installer -notmatch '\.test\.exe$' -or $Installer -eq $OldInstaller) { throw 'Supply a separate offline *.test.exe build.' }
$id = [Guid]::NewGuid().ToString('N')
$root = Join-Path ([IO.Path]::GetFullPath([IO.Path]::GetTempPath())) $id
if (Test-Path -LiteralPath $root) { throw 'Fixture already exists.' }
$fixture = Join-Path $root 'CODEX_HOME'
$skills = Join-Path $fixture 'skills'
$target = Join-Path $skills 'token-usage'
$exe = Join-Path $target 'widget\CodexUsageWidget.exe'
[void][IO.Directory]::CreateDirectory($fixture)

function Start-UpgradeFixture([string]$File, [string]$Arguments, [switch]$Background) {
    $info = [Diagnostics.ProcessStartInfo]::new($File,$Arguments)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.WindowStyle = 'Hidden'
    $info.WorkingDirectory = $root
    foreach ($key in 'TEMP','TMP','LOCALAPPDATA','APPDATA','USERPROFILE') { $info.EnvironmentVariables[$key] = $root }
    $info.EnvironmentVariables['CODEX_HOME'] = $fixture
    $info.EnvironmentVariables['CODEX_UPGRADE_TEST'] = $id
    $info.EnvironmentVariables.Remove('CODEX_THREAD_ID')
    $proc = [Diagnostics.Process]::Start($info)
    if ($Background) { return $proc }
    # Wait for the installer alone, never for the new widget it starts.
    if (!$proc.WaitForExit(90000)) { throw "Timed out: $Arguments" }
    if ($proc.ExitCode -ne 0) { throw "Exit $($proc.ExitCode): $Arguments" }
}

$source = @'
using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
public sealed class Probe : NativeWindow {
    const string Caption = "Codex \u7528\u91cf\u6302\u4ef6";
    static string Marker(string name) { return Path.Combine(Environment.GetEnvironmentVariable("CODEX_HOME"),name); }
    [STAThread] static void Main() {
        var window = new Probe();
        window.CreateHandle(new CreateParams { Caption=Caption, Style=unchecked((int)0x80000000),
            ExStyle=0x8080080, Width=1, Height=1 });
        File.WriteAllText(Marker("old.tmp"), Process.GetCurrentProcess().Id.ToString());
        File.Move(Marker("old.tmp"),Marker("old.ready"));
        Application.Run();
        GC.KeepAlive(window);
    }
    protected override void WndProc(ref Message m) {
        if (m.Msg!=16) { base.WndProc(ref m); return; }
        string path=Marker("preflight.ok");
        if (File.Exists(path) && File.ReadAllText(path).Trim()==Environment.GetEnvironmentVariable("CODEX_UPGRADE_TEST"))
            File.WriteAllText(Marker("old.closed"),Process.GetCurrentProcess().Id.ToString());
        Application.ExitThread();
    }
    delegate bool Callback(IntPtr w,IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(int tid,Callback cb,IntPtr arg);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w,System.Text.StringBuilder buf,int size);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr w,int msg,IntPtr wp,IntPtr lp);
    public static void Close(Process p,string expected) {
        if (p.HasExited) return;
        // Hold this PID's process handle across WM_CLOSE to read its exit code.
        IntPtr handle=p.Handle;
        if (!String.Equals(Path.GetFullPath(p.MainModule.FileName),expected,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected process path.");
        foreach (ProcessThread thread in p.Threads) {
            bool sent=false;
            EnumThreadWindows(thread.Id, delegate(IntPtr w,IntPtr arg) {
                int pid; GetWindowThreadProcessId(w,out pid);
                var text=new System.Text.StringBuilder(80);
                if (pid==p.Id && GetWindowText(w,text,text.Capacity)>0 && text.ToString()==Caption)
                    sent=PostMessage(w,16,IntPtr.Zero,IntPtr.Zero);
                return !sent;
            },IntPtr.Zero);
            if (sent) break;
        }
        if (!p.WaitForExit(8000) || p.ExitCode!=0) throw new InvalidOperationException("No clean WM_CLOSE exit.");
    }
}
'@
[IO.File]::WriteAllText((Join-Path $root 'Probe.cs'),$source)
Start-UpgradeFixture "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" '/nologo /target:winexe /out:Probe.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll Probe.cs'
$stub = Join-Path $root 'Probe.exe'
$probe = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($stub)).GetType('Probe')
Start-UpgradeFixture $OldInstaller ('--test-install "' + $target + '"')
$oldHash = (Get-FileHash -LiteralPath $exe).Hash
[IO.File]::Copy($exe, "$exe.original")
[IO.File]::Copy($stub,$exe,$true)
$previous = Start-UpgradeFixture $exe '' -Background
$pidFile = Join-Path $fixture 'started.pid'
try {
    $ready = Join-Path $fixture 'old.ready'
    for ($i=0; $i -lt 100 -and !(Test-Path -LiteralPath $ready) -and !$previous.HasExited; $i++) { Start-Sleep -Milliseconds 100 }
    if ($previous.HasExited -or [int][IO.File]::ReadAllText($ready) -ne $previous.Id -or
        [IO.Path]::GetFullPath($previous.MainModule.FileName) -ne $exe) { throw 'Old fixture not ready.' }
    Start-UpgradeFixture $Installer "--update $($previous.Id)"
    if (!$previous.HasExited -or $previous.ExitCode -ne 0 -or
        [int][IO.File]::ReadAllText((Join-Path $fixture 'old.closed')) -ne $previous.Id) { throw 'Preflight / WM_CLOSE sequence failed.' }
    $backup = @(Get-ChildItem -LiteralPath $fixture -File -Recurse -Force -Filter 'CodexUsageWidget.exe.original')
    if ($backup.Count -ne 1 -or $backup[0].FullName.StartsWith("$skills\",[StringComparison]::OrdinalIgnoreCase) -or
        (Get-FileHash -LiteralPath $backup[0].FullName).Hash -ne $oldHash) { throw 'Expected one intact backup outside skills.' }
    if ((Get-FileHash -LiteralPath $exe).Hash -in $oldHash,(Get-FileHash -LiteralPath $stub).Hash) { throw 'New widget missing.' }
    $current = [Diagnostics.Process]::GetProcessById([int][IO.File]::ReadAllText($pidFile))
    if ($current.Id -eq $previous.Id -or [IO.Path]::GetFullPath($current.MainModule.FileName) -ne $exe -or
        $current.WaitForExit(1200)) { throw 'New widget not running at the expected path.' }
} finally {
    if (!$previous.HasExited) { $probe::Close($previous,$exe) }
    if ([IO.File]::Exists($pidFile)) {
        $child = [Diagnostics.Process]::GetProcessById([int][IO.File]::ReadAllText($pidFile))
        $probe::Close($child,$exe)
    }
}
Write-Output "Upgrade verified; isolated install retained at $target"

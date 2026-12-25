$ErrorActionPreference = 'Stop'
$widget = Join-Path $PSScriptRoot 'package\token-usage\widget'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Missing .NET Framework x64 compiler' }
Push-Location -LiteralPath $widget
try {
    $flags = @('/nologo','/optimize+','/platform:x64','/codepage:65001','/utf8output','/win32manifest:app.manifest',
               '/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll',
               'Design.cs','Desktop.cs','Program.cs','Statistics.cs')
    & $compiler /target:winexe /out:CodexUsageWidget.exe @flags
    if ($LASTEXITCODE -ne 0) { throw 'Widget compilation failed' }
} finally { Pop-Location }
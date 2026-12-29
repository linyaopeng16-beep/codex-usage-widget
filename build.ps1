param([string]$RuntimeZip)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$version = [IO.File]::ReadAllText((Join-Path $root 'VERSION')).Trim()
if ($version -notmatch '\A(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z') { throw 'Use a three-part release version' }
$src = Join-Path $root 'package\token-usage'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Missing .NET Framework x64 compiler' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('codex-build-' + [Guid]::NewGuid().ToString('N'))
$payload = Join-Path $work 'payload'
$dist = Join-Path $root 'dist'
[void][IO.Directory]::CreateDirectory($payload)
[void][IO.Directory]::CreateDirectory($dist)

# Use the complete official embeddable distribution, including LICENSE.txt.
if (!$RuntimeZip) {
    $RuntimeZip = Join-Path $work 'python-3.14.11-embed-amd64.zip'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://www.python.org/ftp/python/3.14.11/python-3.14.11-embed-amd64.zip' -OutFile $RuntimeZip
}
$expected = '52b9775fe08eb7344068fb2ea161482cd78fdccbbe921603271cd60aaaec5964'
if ((Get-FileHash -LiteralPath $RuntimeZip -Algorithm SHA256).Hash -ne $expected) { throw 'Unexpected runtime SHA256' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $RuntimeZip).Path,(Join-Path $payload 'runtime'))
[IO.File]::WriteAllText((Join-Path $payload 'VERSION'),$version,[Text.Encoding]::ASCII)
foreach ($item in @('SKILL.md','agents\openai.yaml','ui\panel.html','scripts\rates.json',
        'scripts\usage_core.py','scripts\dashboard.py','scripts\rollout_reader.py',
        'widget\meter_server.py','widget\meter_route.py','widget\meter_data.py','widget\history.py','widget\account.py')) {
    $to = Join-Path $payload $item
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
    [IO.File]::Copy((Join-Path $src $item),$to)
}
[IO.File]::Copy((Join-Path $root 'package\INSTALL.md'),(Join-Path $payload 'INSTALL.md'))
[IO.File]::Copy((Join-Path $root 'LICENSE'),(Join-Path $payload 'LICENSE'))
$autoSettings = Join-Path $root 'setup\AutoUpdateSettings.cs'
$common = @('/nologo','/optimize+','/platform:x64','/codepage:65001','/utf8output',
            '/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll')
Push-Location -LiteralPath (Join-Path $src 'widget')
try {
    $widget = Join-Path $payload 'widget\CodexUsageWidget.exe'
    $flags = $common + @('/win32manifest:app.manifest','/reference:System.Web.Extensions.dll',
        'Design.cs','Desktop.cs','Program.cs','Statistics.cs','Updates.cs',$autoSettings)
    & $compiler /target:winexe "/out:$widget" @flags
    if ($LASTEXITCODE) { throw 'Widget compilation failed' }
    $test = Join-Path $work 'VerifyLayout.exe'
    & $compiler /target:exe /main:TestMeter "/out:$test" @flags TestMeter.cs
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    & $test --layout
    if ($LASTEXITCODE) { throw 'Navigation or currency tests failed' }
    $checks = Join-Path $work 'TestUpdates.exe'
    & $compiler @common /target:exe /main:TestUpdates "/out:$checks" /reference:System.Web.Extensions.dll Updates.cs TestUpdates.cs $autoSettings
    if ($LASTEXITCODE) { throw 'Update tests did not compile' }
    & $checks
    if ($LASTEXITCODE) { throw 'Update tests failed' }
} finally { Pop-Location }

$zip = Join-Path $work 'payload.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($payload,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
$name = "Codex-Meter-v$version-win-x64.exe"
$installer = Join-Path $work $name
$setup = Join-Path $root 'setup\Setup.cs'
& $compiler @common /target:winexe /reference:System.IO.Compression.dll "/out:$installer" "/resource:$zip,package.zip" $setup $autoSettings
if ($LASTEXITCODE) { throw 'Installer compilation failed' }
& (Join-Path $root 'setup\Verify.ps1') -Installer $installer
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::Copy($installer,(Join-Path $dist $name),$true)
[IO.File]::WriteAllText((Join-Path $dist 'SHA256.txt'),"$hash  $name"+[Environment]::NewLine,[Text.Encoding]::ASCII)
$manifest = [ordered]@{version=$version;sha256=$hash;bytes=(Get-Item -LiteralPath $installer).Length}
[IO.File]::WriteAllText((Join-Path $dist 'latest.json'),($manifest | ConvertTo-Json -Compress),[Text.Encoding]::ASCII)
Write-Output ("Verified {0} bytes, SHA256 {1}" -f (Get-Item -LiteralPath $installer).Length,$hash)

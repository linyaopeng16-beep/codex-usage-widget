param([Parameter(Mandatory=$true)][string]$OldInstaller,[Parameter(Mandatory=$true)][string]$Installer)
$ErrorActionPreference='Stop'
$work=Join-Path ([IO.Path]::GetTempPath()) ('test-upgrade-'+[Guid]::NewGuid().ToString("N"))
[void][IO.Directory]::CreateDirectory($work)
$stub=Join-Path $work 'payload'
$cc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$ps=Start-Process -FilePath $Installer -ArgumentList @('--test-install',('"'+$stub+'"')) -Wait -WindowStyle Hidden -PassThru
if($ps.ExitCode){throw "Payload extraction failed"}
$dest=Join-Path $stub 'widget\CodexUsageWidget.exe'
$flags=@('/target:winexe','/nologo','/codepage:65001','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/platform:x64')
& $cc @flags "/out:$dest" (Join-Path $PSScriptRoot 'ProbeNew.cs')
if($LASTEXITCODE){throw 'Probe build error'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=Join-Path $work 'probe.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($stub,$zip)
$test=Join-Path $work 'upgrade.test.exe'
& $cc @flags /define:SETUP_TEST /reference:System.IO.Compression.dll "/out:$test" "/resource:$zip,package.zip" (Join-Path $PSScriptRoot 'Setup.cs') (Join-Path $PSScriptRoot 'AutoUpdateSettings.cs')
if($LASTEXITCODE){throw 'Setup test build error'}
& (Join-Path $PSScriptRoot 'TestUpgrade.ps1') -OldInstaller $OldInstaller -Installer $test

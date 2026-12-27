# Run the installer checks in the same .NET Framework as the shipping installer.
# -TestRegistration creates and removes one unique task targeting only a test probe.
param([Parameter(Mandatory=$true)][string]$Installer,[switch]$TestRegistration)
$ErrorActionPreference='Stop'
$installerPath=(Resolve-Path -LiteralPath $Installer).Path
$work=Join-Path ([IO.Path]::GetTempPath()) ('meter-start-'+[Guid]::NewGuid().ToString('N'))
$target=Join-Path $work 'skills\token-usage'
$proc=Start-Process -FilePath $installerPath -ArgumentList @('--test-install',('"'+$target+'"')) -WindowStyle Hidden -Wait -PassThru
if($proc.ExitCode -ne 0){throw 'Isolated install failed'}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$test=Join-Path $work 'TestClientStartup.exe'
& $compiler /nologo /target:exe /platform:x64 /codepage:65001 /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$test" "$PSScriptRoot\TestClientStartup.cs"
if($LASTEXITCODE){throw 'Startup test build failed'}
$mode=if($TestRegistration){'--test-registration'}else{'--read-only'}
& $test $installerPath $mode
if($LASTEXITCODE){throw "Startup test failed in $work"}

param([string]$RuntimeZip)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
& (Join-Path $root 'build.ps1') -RuntimeZip $RuntimeZip
$dist = Join-Path $root 'dist'
$web = Join-Path $root 'docs'
$feed = Get-Content -Raw -LiteralPath (Join-Path $dist 'latest.json') | ConvertFrom-Json
$version = $feed.version
$name = "Codex-Meter-v$version-win-x64.exe"
$binary = Join-Path $dist $name
if ((Get-FileHash -LiteralPath $binary).Hash -ne $feed.sha256 -or (Get-Item -LiteralPath $binary).Length -ne $feed.bytes) { throw 'Inconsistent release files' }
if (Test-Path -LiteralPath (Join-Path $web 'latest.json')) {
    $prior = Get-Content -Raw -LiteralPath (Join-Path $web 'latest.json') | ConvertFrom-Json
    if ([Version]$version -le [Version]$prior.version) { throw 'Increment VERSION before publishing' }
}
if (Test-Path -LiteralPath (Join-Path $web $name)) { throw 'This release already exists' }
[IO.File]::Copy($binary,(Join-Path $web $name))
[IO.File]::Copy((Join-Path $dist 'SHA256.txt'),(Join-Path $web "SHA256-v$version.txt"))
[IO.File]::Copy((Join-Path $dist 'latest.json'),(Join-Path $web 'latest.json'),$true)
Write-Output "Staged $name. Commit the manifest, installer, checksum, release notes and source together on main. Sync docs to gh-pages."

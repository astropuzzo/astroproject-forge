[CmdletBinding()]
param([switch]$SkipBuild)

# One app for Windows, Linux and macOS: the same project, with nothing left out on any of them.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'dotnet/AstroForge.CrossPlatform/AstroForge.CrossPlatform.csproj'
if (-not $SkipBuild) {
    $local = Join-Path $root '.dotnet/dotnet.exe'
    $dotnet = if ($IsWindows -and (Test-Path -LiteralPath $local)) { $local } else { 'dotnet' }
    & $dotnet build $project -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}
$text = Get-Content -LiteralPath $project -Raw
if ($text -match 'net\d+\.\d+-(windows|macos)' -or $text -match 'Condition=.*RuntimeIdentifier') { throw 'The app project must target every system alike.' }
if (Test-Path (Join-Path $root 'dotnet/AstroForge.App')) { throw 'The Avalonia app is the only interface.' }
Write-Host 'PASS: one app project for every system.'

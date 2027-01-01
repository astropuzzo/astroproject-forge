[CmdletBinding()]
param()

# What the app must keep doing, checked in its sources. How it behaves is checked by the app itself: --smoke-test.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root 'dotnet/AstroForge.CrossPlatform'
$files = Get-ChildItem -LiteralPath $app -Recurse -File | Where-Object { $_.Extension -in '.cs', '.axaml' -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
$failures = [Collections.Generic.List[string]]::new()

# Every text exists in both languages.
foreach ($file in $files | Where-Object Extension -eq '.axaml') {
    $xaml = Get-Content -LiteralPath $file.FullName -Raw -Encoding utf8
    foreach ($match in [regex]::Matches($xaml, '\b(?:Text|Content|PlaceholderText|ToolTip\.Tip|AutomationProperties\.Name)="([^"{][^"]*)"')) {
        $value = $match.Groups[1].Value
        if ($value -match '\p{L}{3,}' -and $value -notmatch '^Ctrl\+' -and $value -ne 'AstroProject Forge') { $failures.Add("$($file.Name): text in one language only: $value") }
    }
    foreach ($match in [regex]::Matches($xaml, "\{l:T ([^}]*)\}")) {
        if ($match.Groups[1].Value -notmatch "It='[^']+'" -or $match.Groups[1].Value -notmatch "En='[^']+'") { $failures.Add("$($file.Name): incomplete text: $($match.Value)") }
    }
}
$sources = ($files | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw -Encoding utf8 }) -join "`n"
if ($sources -match [char]0x2014) { $failures.Add('em dash in the interface') }

$installer = Get-Content -LiteralPath (Join-Path $root 'installer/AstroProjectForge.iss') -Raw -Encoding utf8
$contracts = [ordered]@{
    'visible Windows update'       = $sources.Contains('"/SILENT"') -and -not $sources.Contains('"/VERYSILENT"') -and $sources.Contains('"/APFVISIBLE=1"')
    'relaunch after an update'     = $installer.Contains('Parameters: "--updated"')
    'project file association'     = $installer.Contains('""%1""') -and $sources.Contains('.astroforge')
    'installer ships this app'     = $installer.Contains('#define MyAppExeName "AstroProjectForge.exe"')
    'settings of older versions'   = $sources.Contains('JsonExtensionData')
    'drag and drop'                = $sources.Contains('DragDrop.DropEvent')
    'map from the keyboard'        = $sources.Contains('Key.Left') -and $sources.Contains('Key.Space') -and $sources.Contains('Key.Enter')
    'animations can be turned off' = $sources.Contains('SystemParametersInfoW') -and $sources.Contains('Motion.Reduced')
}
foreach ($contract in $contracts.GetEnumerator()) { if (-not $contract.Value) { $failures.Add("missing: $($contract.Key)") } }
if ($failures.Count -gt 0) { throw "UI contract:`n - $($failures -join "`n - ")" }
Write-Host "UI CONTRACT PASSED: $($contracts.Count) checks, both languages complete" -ForegroundColor Green

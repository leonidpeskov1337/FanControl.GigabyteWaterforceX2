param([switch]$ApproveInstall, [string]$CandidateDllSha256, [string]$BootstrapDllSha256, [string]$RollbackFrom)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$fcDirectory = 'C:\Program Files (x86)\FanControl'
$fcExe = Join-Path $fcDirectory 'FanControl.exe'
$plugins = Join-Path $fcDirectory 'Plugins'
$dll = Join-Path $plugins 'FanControl.GigabyteWaterforce.dll'
$hid = Join-Path $plugins 'HidSharp.dll'
$sidecar = Join-Path $plugins 'FanControl.GigabyteWaterforce.json'
$setupDir = Join-Path $plugins 'GigabyteWaterforce.Setup'
$candidateDirectory = Join-Path $root '.research\plugin-target-candidate-v2'
$bootstrapOut = Join-Path $root 'Bootstrap\bin\Release\net9.0'
if (-not $ApproveInstall -and -not $RollbackFrom) {
    'PLAN ONLY: back up the installed plugin, sidecar and active profile; exit FanControl gracefully (no forced kill);'
    'install the EXACT tested V2 DLL (.research\plugin-target-candidate-v2), the unchanged HidSharp and the full Bootstrap helper output under Plugins\GigabyteWaterforce.Setup;'
    'write the first-load V2 sidecar (ControlContract X2TargetRpmV2, CpuSensorId auto, SetupSchemaVersion 0); start FanControl normally so the helper creates presets.'
    'Requires an elevated PowerShell and -CandidateDllSha256 -BootstrapDllSha256. Rollback: -RollbackFrom <backup directory>.'
    return
}
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Requires an elevated PowerShell. No action performed.' }
if (Get-Process GCC,AorusLcdService,RGBFusion,SignalRgb,OpenRGB -ErrorAction SilentlyContinue) { throw 'Competing controller present; nothing stopped by this script.' }
function Request-Exit {
    $fc = @(Get-Process FanControl -ErrorAction SilentlyContinue)
    if ($fc.Count -gt 1) { throw 'More than one FanControl process.' }
    if ($fc.Count -eq 1) {
        Start-Process -FilePath $fcExe -ArgumentList '--exit' -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null
        if (-not $fc[0].WaitForExit(15000)) { throw 'Graceful FanControl exit failed; no forced kill.' }
    }
    if (Get-Process FanControl -ErrorAction SilentlyContinue) { throw 'FanControl remains or restarted.' }
}
$cache = Get-Content -LiteralPath (Join-Path $fcDirectory 'Configurations\CACHE') -Raw | ConvertFrom-Json
$configurationDirectory = [IO.Path]::GetFullPath((Join-Path $fcDirectory 'Configurations')).TrimEnd('\')
$activeDirectory = if ($cache.CustomConfigFolder) { [IO.Path]::GetFullPath($cache.CustomConfigFolder).TrimEnd('\') } else { $configurationDirectory }
if ($activeDirectory -ine $configurationDirectory -or [IO.Path]::GetFileName($cache.CurrentConfigFileName) -cne $cache.CurrentConfigFileName) { throw 'Active profile is outside the reviewed configuration directory.' }
$profilePath = Join-Path $activeDirectory $cache.CurrentConfigFileName

if ($RollbackFrom) {
    $b = [IO.Path]::GetFullPath($RollbackFrom)
    if ((Split-Path $b -Parent) -ine (Join-Path $root '.research\deployment-backups') -or -not (Test-Path (Join-Path $b 'manifest.json'))) { throw 'Not a reviewed deployment backup directory.' }
    Request-Exit
    Copy-Item -LiteralPath (Join-Path $b 'FanControl.GigabyteWaterforce.dll') -Destination $dll -Force
    Copy-Item -LiteralPath (Join-Path $b 'HidSharp.dll') -Destination $hid -Force
    Copy-Item -LiteralPath (Join-Path $b 'FanControl.GigabyteWaterforce.json') -Destination $sidecar -Force
    Copy-Item -LiteralPath (Join-Path $b 'profile.json') -Destination $profilePath -Force
    if (Test-Path -LiteralPath $setupDir) { Rename-Item -LiteralPath $setupDir -NewName ('GigabyteWaterforce.Setup.rolledback-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmss')) }
    Start-Process -FilePath $fcExe -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null
    'Rolled back to the backed-up installation and profile; FanControl restarted.'
    return
}

function Test-Hash([string]$path, [string]$expected, [string]$what) {
    if ($expected -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $expected) { throw "Exact reviewed hash required for $what." }
}
$stagedDll = Join-Path $candidateDirectory 'FanControl.GigabyteWaterforce.dll'
Test-Hash $stagedDll $CandidateDllSha256 'tested candidate DLL'
Test-Hash (Join-Path $bootstrapOut 'FanControl.GigabyteWaterforce.Bootstrap.dll') $BootstrapDllSha256 'Bootstrap helper'
if ((Get-FileHash -LiteralPath (Join-Path $candidateDirectory 'HidSharp.dll')).Hash -ne (Get-FileHash -LiteralPath $hid).Hash) { throw 'Installed HidSharp differs from the tested one.' }
if ((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -ne '61B52C6EDC866A48789254B80B2AF541118012DF009D97C163544A3B0302F499') { throw 'Installed plugin is not the reviewed earlier build; review before installing.' }
if (Test-Path -LiteralPath $setupDir) { throw 'Setup directory already exists; review before installing.' }
$profile = Get-Content -LiteralPath $profilePath -Raw | ConvertFrom-Json
if ($profile.__VERSION__ -ne '287') { throw 'Unexpected profile version.' }

$run = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$backup = Join-Path $root ('.research\deployment-backups\v2-install-' + $run)
New-Item -ItemType Directory -Path $backup | Out-Null
Copy-Item -LiteralPath $dll -Destination (Join-Path $backup 'FanControl.GigabyteWaterforce.dll')
Copy-Item -LiteralPath $hid -Destination (Join-Path $backup 'HidSharp.dll')
Copy-Item -LiteralPath $sidecar -Destination (Join-Path $backup 'FanControl.GigabyteWaterforce.json')
Copy-Item -LiteralPath $profilePath -Destination (Join-Path $backup 'profile-before-exit.json')
Request-Exit
# Re-read after exit: FanControl saves its in-memory profile on graceful exit.
Copy-Item -LiteralPath $profilePath -Destination (Join-Path $backup 'profile.json')
[ordered]@{ run=$run; candidateDllSha256=$CandidateDllSha256; bootstrapDllSha256=$BootstrapDllSha256; v1DllSha256='61B52C6EDC866A48789254B80B2AF541118012DF009D97C163544A3B0302F499' } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $backup 'manifest.json')
try {
    Copy-Item -LiteralPath $stagedDll -Destination $dll -Force
    New-Item -ItemType Directory -Path $setupDir | Out-Null
    Copy-Item -Path (Join-Path $bootstrapOut '*') -Destination $setupDir -Recurse
    [IO.File]::WriteAllText($sidecar, '{"EnableExperimentalX2Controls":true,"ControlContract":"X2TargetRpmV2","CpuSensorId":"auto","SetupSchemaVersion":0}', [Text.UTF8Encoding]::new($false))
    Test-Hash $dll $CandidateDllSha256 'installed DLL after copy'
}
catch {
    Copy-Item -LiteralPath (Join-Path $backup 'FanControl.GigabyteWaterforce.dll') -Destination $dll -Force
    Copy-Item -LiteralPath (Join-Path $backup 'FanControl.GigabyteWaterforce.json') -Destination $sidecar -Force
    Start-Process -FilePath $fcExe -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null
    throw ('Install failed and the previous plugin was restored: ' + $_.Exception.Message)
}
Start-Process -FilePath $fcExe -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null
"Installed. Backup: $backup"

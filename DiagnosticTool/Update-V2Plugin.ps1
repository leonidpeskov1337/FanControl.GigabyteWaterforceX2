param([switch]$ApproveUpdate, [string]$OldDllSha256, [string]$NewDllSha256, [string]$ReviewedCliSha256, [string]$StagedFolder = 'plugin-v2-fix-candidate')
$ErrorActionPreference = 'Stop'
if (-not $ApproveUpdate) {
    'PLAN ONLY: replace the installed V2 plugin DLL with the fixed build (restore-on-exit via cached CPU + saved baseline).'
    'Backs up DLL/sidecar/profile, exits FanControl gracefully, copies the pinned DLL, seeds the saved baseline (original Quiet/Balanced + curves), restarts FanControl,'
    'then exits it once and reads the cooler back (must be Quiet/Balanced with the original curves) before restarting normal monitoring.'
    return
}
$root = Split-Path $PSScriptRoot -Parent
$fcDirectory = 'C:\Program Files (x86)\FanControl'; $fcExe = Join-Path $fcDirectory 'FanControl.exe'
$cli = Join-Path $PSScriptRoot 'bin\Release\net9.0\DiagnosticTool.dll'; $dotnetExe = 'C:\Program Files\dotnet\dotnet.exe'
$dll = Join-Path $fcDirectory 'Plugins\FanControl.GigabyteWaterforce.dll'
$sidecar = Join-Path $fcDirectory 'Plugins\FanControl.GigabyteWaterforce.json'
if ($StagedFolder -notmatch '^plugin-v2-[a-z0-9-]+$') { throw 'Unexpected staging folder name.' }
$staged = Join-Path (Join-Path $root '.research') (Join-Path $StagedFolder 'FanControl.GigabyteWaterforce.dll')
$seed = Join-Path $root '.research\captures\x2-baseline-seed.json'
$baselineDir = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'FanControl.GigabyteWaterforce'
function Test-Hash([string]$path, [string]$expected, [string]$what) { if ($expected -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $expected) { throw "Exact reviewed hash required for $what." } }
Test-Hash $dll $OldDllSha256 'installed (old V2) DLL'; Test-Hash $staged $NewDllSha256 'fixed DLL'; Test-Hash $cli $ReviewedCliSha256 'CLI'
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Requires an elevated PowerShell. No action performed.' }
if (Get-Process GCC,AorusLcdService,RGBFusion,SignalRgb,OpenRGB -ErrorAction SilentlyContinue) { throw 'Competing controller present.' }
$cache = Get-Content -LiteralPath (Join-Path $fcDirectory 'Configurations\CACHE') -Raw | ConvertFrom-Json
if ($cache.CustomConfigFolder -and ([IO.Path]::GetFullPath($cache.CustomConfigFolder).TrimEnd('\') -ine (Join-Path $fcDirectory 'Configurations'))) { throw 'Unexpected profile directory.' }
$profilePath = Join-Path $fcDirectory ('Configurations\' + $cache.CurrentConfigFileName)
function Request-Exit {
    $fc = @(Get-Process FanControl -ErrorAction SilentlyContinue)
    if ($fc.Count -gt 1) { throw 'More than one FanControl process.' }
    if ($fc.Count -eq 1) {
        Start-Process -FilePath $fcExe -ArgumentList '--exit' -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null
        if (-not $fc[0].WaitForExit(20000)) { throw 'Graceful FanControl exit failed; no forced kill.' }
    }
    if (Get-Process FanControl -ErrorAction SilentlyContinue) { throw 'FanControl remains or restarted.' }
}
function Start-Host { Start-Process -FilePath $fcExe -WorkingDirectory $fcDirectory -WindowStyle Hidden | Out-Null }
$run = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$backup = Join-Path $root ('.research\deployment-backups\v2-fix-update-' + $run)
New-Item -ItemType Directory -Path $backup | Out-Null
Copy-Item -LiteralPath $dll -Destination (Join-Path $backup 'FanControl.GigabyteWaterforce.dll')
Copy-Item -LiteralPath $sidecar -Destination (Join-Path $backup 'FanControl.GigabyteWaterforce.json')
$verified = $false
try {
    Request-Exit
    Copy-Item -LiteralPath $profilePath -Destination (Join-Path $backup 'profile.json')
    Copy-Item -LiteralPath $staged -Destination $dll -Force
    Test-Hash $dll $NewDllSha256 'installed DLL after copy'
    New-Item -ItemType Directory -Force -Path $baselineDir | Out-Null
    if (-not (Test-Path -LiteralPath (Join-Path $baselineDir 'x2-baseline.json'))) { Copy-Item -LiteralPath $seed -Destination (Join-Path $baselineDir 'x2-baseline.json') }
    Start-Host; Start-Sleep -Seconds 45
    $ipc = Join-Path $backup 'ipc-after-update.jsonl'
    & $dotnetExe $cli ipc-sensors --samples 8 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory $fcDirectory --log $ipc | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Host did not publish sensors after the update.' }
    Request-Exit     # the real exit path: the host's sensor pipe closes first; the plugin must still restore the originals
    $post = Join-Path $backup 'post-exit-inspect.jsonl'
    & $dotnetExe $cli inspect --log $post | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cooler inspection after exit failed.' }
    $cfg = (Get-Content -LiteralPath $post | ForEach-Object { $_ | ConvertFrom-Json } | Where-Object kind -eq 'configuration' | Select-Object -Last 1).configuration
    $fan = ($cfg.FanCurve | ForEach-Object { "$($_.Temperature):$($_.Rpm)" }) -join ','; $pump = ($cfg.PumpCurve | ForEach-Object { "$($_.Temperature):$($_.Rpm)" }) -join ','
    if ($cfg.FanMode -ne 6 -or $cfg.PumpMode -ne 0 -or $fan -ne '0:1000,30:1000,50:1500,80:2500' -or $pump -ne '0:2800,30:2800,50:2800,80:2800') { throw "Exit did not restore the originals (fan mode $($cfg.FanMode), pump mode $($cfg.PumpMode), fan $fan, pump $pump)." }
    $verified = $true
}
finally {
    if (-not (Get-Process FanControl -ErrorAction SilentlyContinue)) { Start-Host }
    "Backup: $backup; exit-restoration verified: $verified"
}
